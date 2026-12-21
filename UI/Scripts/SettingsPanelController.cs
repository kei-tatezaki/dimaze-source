using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 設定パネルの開閉（第1段階: タブ表示まで）。Hierarchy は Editor 手置き。
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsPanelController : MonoBehaviour, IUiPadFocusProvider
{
    [SerializeField] SettingsMenuPanel menuPanel;

    public bool IsOpen => gameObject.activeSelf;

    void Awake()
    {
        if (menuPanel == null)
            menuPanel = this.GetComponentOrNull<SettingsMenuPanel>() ?? GetComponentInChildren<SettingsMenuPanel>(true);
    }

    public void Open()
    {
        gameObject.SetActive(true);
        SettingsPanelBootstrap.Prepare(transform);

        if (menuPanel != null)
            menuPanel.ShowGeneralPanel();
        else
            Debug.LogWarning("[SettingsPanelController] SettingsMenuPanel が未設定です。", this);

        transform.SetAsLastSibling();
        UiCursorPolicy.ApplyMenuCursor();
        FocusDefault();
    }

    public void Close()
    {
        gameObject.SetActive(false);
        UiCursorPolicy.ApplyMenuCursor();
    }

    public Selectable GetDefaultFocusSelectable() =>
        menuPanel != null ? menuPanel.GetDefaultFocusSelectable() : null;

    void FocusDefault()
    {
        Selectable focus = GetDefaultFocusSelectable();
        if (focus != null)
            UiInputMode.FocusOrClear(null, focus);
    }
}
