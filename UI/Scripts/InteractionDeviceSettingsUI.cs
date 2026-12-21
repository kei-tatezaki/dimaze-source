using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Play 設定でインタラクション操作を「キーボード（E）」か「ゲームパッド」か選ぶ。
/// </summary>
public class InteractionDeviceSettingsUI : MonoBehaviour, ISettingsOptionRow
{
    [Tooltip("「キーボード」モード用の Button")]
    [SerializeField] Button keyboardButton;
    [Tooltip("「ゲームパッド」モード用の Button")]
    [SerializeField] Button gamepadButton;

    [Header("見た目（選択中＝明るい／未選択＝暗い）")]
    // 設定画面の色はタブ（金）に合わせる。ここだけ青だと、選ばれている物が別の系統に見える。
    [SerializeField] Color selectedModeColor = new Color(0.96f, 0.78f, 0.28f, 1f);
    [SerializeField] Color unselectedModeColor = new Color(0.21f, 0.27f, 0.34f, 1f);
    [SerializeField] Color unselectedHoverColor = new Color(0.28f, 0.35f, 0.43f, 1f);
    [SerializeField] Color selectedLabelColor = new Color(0.07f, 0.09f, 0.12f, 1f);
    [SerializeField] Color unselectedLabelColor = new Color(0.78f, 0.80f, 0.84f, 1f);

    void Awake()
    {
        EnsureWired();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (keyboardButton != null && gamepadButton != null && keyboardButton == gamepadButton)
            Debug.LogWarning("[InteractionDeviceSettingsUI] Keyboard と Gamepad に同じ Button が割り当てられています。", this);
    }
#endif

    void OnEnable()
    {
        EnsureWired();
        GameSettings.InteractionInputDeviceChanged += OnInteractionInputDeviceChanged;
        RefreshButtonVisuals();
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= OnInteractionInputDeviceChanged;
    }

    void OnInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        RefreshButtonVisuals();
    }

    /// <summary>SystemMenuOverlay から設定パネル表示時に呼ぶ（Prefab の OnClick 未設定対策）。</summary>
    public void EnsureWired()
    {
        ResolveReferencesIfNeeded();
        WireClickListeners();
    }

    public void Configure(Button keyboard, Button gamepad)
    {
        keyboardButton = keyboard;
        gamepadButton = gamepad;
        WireClickListeners();
        RefreshButtonVisuals();
    }

    public void OnClickKeyboard()
    {
        GameSettings.SetInteractionInputDevice(GameSettings.InteractionInputDevice.Keyboard);
    }

    public void OnClickGamepad()
    {
        GameSettings.SetInteractionInputDevice(GameSettings.InteractionInputDevice.Gamepad);
    }

    // ── パッドの左右（SettingsRowNav から） ────────────────
    public int OptionCount => 2;

    public int ActiveOptionIndex =>
        GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad ? 1 : 0;

    public void SelectOption(int index)
    {
        if (index == 1)
            OnClickGamepad();
        else
            OnClickKeyboard();
    }

    void ResolveReferencesIfNeeded()
    {
        if (keyboardButton != null && gamepadButton != null)
            return;

        Transform row = transform;
        if (row.name != "SettingRow_Interaction")
        {
            Transform found = FindDeepChild(transform, "SettingRow_Interaction");
            if (found != null)
                row = found;
        }

        if (keyboardButton == null)
            keyboardButton = FindButton(row, "KeyboardButton") ?? FindButton(row, "Button");
        if (gamepadButton == null)
            gamepadButton = FindButton(row, "GamepadButton") ?? FindButton(row, "Button (1)");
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
        if (keyboardButton != null)
        {
            keyboardButton.onClick.RemoveListener(OnClickKeyboard);
            keyboardButton.onClick.AddListener(OnClickKeyboard);
        }

        if (gamepadButton != null)
        {
            gamepadButton.onClick.RemoveListener(OnClickGamepad);
            gamepadButton.onClick.AddListener(OnClickGamepad);
        }
    }

    void RefreshButtonVisuals()
    {
        ClearSelectionOnOurButtons();

        GameSettings.InteractionInputDevice mode = GameSettings.CurrentInteractionInputDevice;
        ApplySelectableVisual(keyboardButton, mode == GameSettings.InteractionInputDevice.Keyboard);
        ApplySelectableVisual(gamepadButton, mode == GameSettings.InteractionInputDevice.Gamepad);
    }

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

        if (keyboardButton != null && sel == keyboardButton.gameObject)
            es.SetSelectedGameObject(null);
        else if (gamepadButton != null && sel == gamepadButton.gameObject)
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
