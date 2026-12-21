using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Play 設定でダッシュ（Shift／スプリント）を「長押し」か「切り替え」か選ぶ。
/// GameSettings と SimplePlayerController の挙動と同期する。
/// </summary>
public class SprintModeSettingsUI : MonoBehaviour, ISettingsOptionRow
{
    [Tooltip("「長押し」モード用の Button")]
    [SerializeField] Button holdDashButton;
    [Tooltip("「切り替え」モード用の Button")]
    [SerializeField] Button toggleDashButton;

    [Header("見た目（選択中＝明るい／未選択＝暗い）")]
    // 設定画面の色はタブ（金）に合わせる。ここだけ青だと、選ばれている物が別の系統に見える。
    [SerializeField] Color selectedModeColor = new Color(0.96f, 0.78f, 0.28f, 1f);
    [SerializeField] Color unselectedModeColor = new Color(0.21f, 0.27f, 0.34f, 1f);
    [SerializeField] Color unselectedHoverColor = new Color(0.28f, 0.35f, 0.43f, 1f);
    [SerializeField] Color selectedLabelColor = new Color(0.07f, 0.09f, 0.12f, 1f);
    [SerializeField] Color unselectedLabelColor = new Color(0.78f, 0.80f, 0.84f, 1f);

    void Awake()
    {
        ResolveReferencesIfNeeded();
        WireClickListeners();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (holdDashButton != null && toggleDashButton != null && holdDashButton == toggleDashButton)
            Debug.LogWarning("[SprintModeSettingsUI] Hold と Toggle に同じ Button が割り当てられています。それぞれ別の Button を参照してください。", this);
    }
#endif

    void OnEnable()
    {
        ResolveReferencesIfNeeded();
        GameSettings.SprintModeChanged += OnSprintModeChanged;
        RefreshButtonVisuals();
    }

    void OnDisable()
    {
        GameSettings.SprintModeChanged -= OnSprintModeChanged;
    }

    void OnSprintModeChanged(GameSettings.SprintMode _)
    {
        RefreshButtonVisuals();
    }

    public void Configure(Button hold, Button toggle)
    {
        holdDashButton = hold;
        toggleDashButton = toggle;
        EnsureWired();
    }

    /// <summary>設定パネル表示時に Prefab の OnClick 未設定対策。</summary>
    public void EnsureWired()
    {
        ResolveReferencesIfNeeded();
        WireClickListeners();
        RefreshButtonVisuals();
    }

    public void OnClickHoldDash()
    {
        GameSettings.SetSprintMode(GameSettings.SprintMode.Hold);
        RefreshButtonVisuals();
    }

    public void OnClickToggleDash()
    {
        GameSettings.SetSprintMode(GameSettings.SprintMode.Toggle);
        RefreshButtonVisuals();
    }

    // ── パッドの左右（SettingsRowNav から） ────────────────
    public int OptionCount => 2;

    public int ActiveOptionIndex =>
        GameSettings.CurrentSprintMode == GameSettings.SprintMode.Toggle ? 1 : 0;

    public void SelectOption(int index)
    {
        if (index == 1)
            OnClickToggleDash();
        else
            OnClickHoldDash();
    }

    void ResolveReferencesIfNeeded()
    {
        if (holdDashButton != null && toggleDashButton != null)
            return;

        Transform row = transform;
        if (row.name != "SettingRow_Dash")
        {
            Transform found = FindDeepChild(transform, "SettingRow_Dash");
            if (found != null)
                row = found;
        }

        if (holdDashButton == null)
            holdDashButton = FindButton(row, "HoldDashButton") ?? FindButton(row, "Button");
        if (toggleDashButton == null)
            toggleDashButton = FindButton(row, "ToggleDashButton") ?? FindButton(row, "Button (1)");
    }

    static Button FindButton(Transform parent, string objectName)
    {
        Transform t = FindDeepChild(parent, objectName);
        return t != null ? t.GetComponent<Button>() : null;
    }

    static Transform FindDeepChild(Transform parent, string objectName)
    {
        if (parent == null || string.IsNullOrEmpty(objectName))
            return null;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == objectName)
                return child;

            Transform nested = FindDeepChild(child, objectName);
            if (nested != null)
                return nested;
        }

        return null;
    }

    void WireClickListeners()
    {
        if (holdDashButton != null)
        {
            holdDashButton.onClick.RemoveListener(OnClickHoldDash);
            holdDashButton.onClick.AddListener(OnClickHoldDash);
        }

        if (toggleDashButton != null)
        {
            toggleDashButton.onClick.RemoveListener(OnClickToggleDash);
            toggleDashButton.onClick.AddListener(OnClickToggleDash);
        }
    }

    void RefreshButtonVisuals()
    {
        ClearSelectionOnOurButtons();

        GameSettings.SprintMode mode = GameSettings.CurrentSprintMode;
        ApplySelectableVisual(holdDashButton, mode == GameSettings.SprintMode.Hold);
        ApplySelectableVisual(toggleDashButton, mode == GameSettings.SprintMode.Toggle);
    }

    /// <summary>
    /// EventSystem がどちらかを Selected にしていると、ColorBlock の Normal と見た目がずれることがある。
    /// </summary>
    void ClearSelectionOnOurButtons()
    {
        // パッドの選択式ではここで選択を落とすと、**行の焦点ごと消えて入力が死ぬ。**
        if (UiInputMode.IsSelectionMode)
            return;

        EventSystem es = EventSystem.current;
        if (es == null)
            return;
        GameObject sel = es.currentSelectedGameObject;
        if (sel == null)
            return;
        if (holdDashButton != null && sel == holdDashButton.gameObject)
            es.SetSelectedGameObject(null);
        else if (toggleDashButton != null && sel == toggleDashButton.gameObject)
            es.SetSelectedGameObject(null);
    }

    void ApplySelectableVisual(Button button, bool isSelectedMode)
    {
        if (button == null)
            return;

        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        Color bg = isSelectedMode ? selectedModeColor : unselectedModeColor;
        if (button.targetGraphic is Image image)
            image.color = bg;

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
            label.color = isSelectedMode ? selectedLabelColor : unselectedLabelColor;
    }
}
