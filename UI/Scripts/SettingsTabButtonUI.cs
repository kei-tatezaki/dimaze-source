using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Valorant 風設定タブ。選択中はゴールド文字＋下線。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class SettingsTabButtonUI : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler,
    ISelectHandler, IDeselectHandler
{
    [SerializeField] TextMeshProUGUI label;
    [SerializeField] Image underline;
    [SerializeField] Color inactiveColor = SettingsPanelTheme.TabInactive;
    [SerializeField] Color activeColor = SettingsPanelTheme.TabActive;
    [SerializeField] Color hoverColor = SettingsPanelTheme.TabHover;

    Button _button;
    bool _activeTab;
    bool _hovered;
    bool _selected;
    bool _pressed;

    void Awake()
    {
        _button = GetComponent<Button>();
        if (label == null)
        {
            label = transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
            if (label == null)
                label = GetComponentInChildren<TextMeshProUGUI>(true);
        }
        if (underline == null)
            underline = transform.Find("Underline")?.GetComponent<Image>();

        if (_button != null)
            _button.transition = Selectable.Transition.None;
    }

    void OnEnable() => RefreshVisual();

    public void SetActiveTab(bool active)
    {
        _activeTab = active;
        RefreshVisual();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!InputDevicePreference.UsesGamepadInput())
        {
            _hovered = true;
            RefreshVisual();
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (!InputDevicePreference.UsesGamepadInput())
        {
            _hovered = false;
            RefreshVisual();
        }
    }

    /// <summary>
    /// タブは transition = None なので、押した手応えを自前で出す。
    /// 押した瞬間に何も変わらないと、**効いていないと思ってもう一度押される。**
    /// </summary>
    public void OnPointerDown(PointerEventData eventData)
    {
        _pressed = true;
        RefreshVisual();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        _pressed = false;
        RefreshVisual();
    }

    public void OnSelect(BaseEventData eventData)
    {
        _selected = true;
        RefreshVisual();
        TrySwitchPanelOnFocus();
    }

    public void OnDeselect(BaseEventData eventData)
    {
        _selected = false;
        RefreshVisual();
    }

    void RefreshVisual()
    {
        if (label == null)
            return;

        bool gamepad = InputDevicePreference.UsesGamepadInput();
        bool highlighted = _activeTab || (gamepad && _selected) || (!gamepad && _pressed);

        if (highlighted)
            label.color = activeColor;
        else if (!gamepad && _hovered)
            label.color = hoverColor;
        else
            label.color = inactiveColor;

        label.fontStyle = highlighted ? FontStyles.Bold : FontStyles.Normal;

        if (underline != null)
        {
            underline.enabled = _activeTab;
            underline.color = activeColor;
        }
    }

    void TrySwitchPanelOnFocus()
    {
        if (!InputDevicePreference.UsesGamepadInput() || _button == null)
            return;

        SettingsMenuPanel menuPanel = GetComponentInParent<SettingsMenuPanel>();
        if (menuPanel == null)
        {
            Transform root = transform;
            while (root != null && root.name != "SettingsPanel")
                root = root.parent;

            menuPanel = root != null ? root.GetComponent<SettingsMenuPanel>() : null;
        }

        menuPanel?.NotifyTabFocused(_button);
    }
}
