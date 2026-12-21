using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 設定パネルの CloseButton。通常はタブと同じ色、選択時のみ赤。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class SettingsPanelCloseButtonUI : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    [SerializeField] TextMeshProUGUI label;
    [SerializeField] Color normalColor = SettingsPanelTheme.TabInactive;
    [SerializeField] Color hoverColor = SettingsPanelTheme.TabHover;
    [SerializeField] Color selectedColor = SettingsPanelTheme.CloseButtonText;

    Button _button;
    bool _hovered;
    bool _selected;

    void Awake()
    {
        _button = GetComponent<Button>();
        _button.transition = Selectable.Transition.None;

        if (label == null)
            label = GetComponentInChildren<TextMeshProUGUI>(true);

        DestroyLegacyOutline();
    }

    void OnEnable() => RefreshVisual();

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

    public void OnSelect(BaseEventData eventData)
    {
        _selected = true;
        RefreshVisual();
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
        if (gamepad && _selected)
            label.color = selectedColor;
        else if (!gamepad && _hovered)
            label.color = hoverColor;
        else
            label.color = normalColor;
    }

    void DestroyLegacyOutline()
    {
        Transform legacy = transform.Find("CloseSelectionOutline");
        if (legacy != null)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                DestroyImmediate(legacy.gameObject);
            else
#endif
                Destroy(legacy.gameObject);
        }
    }
}
