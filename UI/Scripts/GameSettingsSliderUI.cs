using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>設定スライダー 1 行。GameSettings と双方向同期。行は Editor で手置き。</summary>
[DisallowMultipleComponent]
public class GameSettingsSliderUI : MonoBehaviour
{
    public enum SettingKind
    {
        MasterVolume = 0,
        LookSensitivity = 1,
        BgmVolume = 2,
        SfxVolume = 3,
        MinimapZoom = 4,
    }

    bool IsVolume => setting != SettingKind.LookSensitivity && setting != SettingKind.MinimapZoom;

    [SerializeField] SettingKind setting = SettingKind.MasterVolume;
    [SerializeField] Slider slider;
    [SerializeField] TMP_Text valueLabel;

    bool suppressCallback;
    bool pendingRefresh;

    const string MinimapZoomRowName = "SettingRow_MinimapZoom";
    static bool s_cloningMinimapRow;

    void Awake()
    {
        EnsureMinimapZoomRowNextToSensitivity();
    }

    /// <summary>
    /// 「ミニマップの拡大」行（2026-10-26 追加）。Main Canvas.prefab には焼いてあるが、
    /// タイトルシーンの設定画面はシーン側にあり保存していないので、感度の行を複製してすぐ下に足す。
    /// </summary>
    void EnsureMinimapZoomRowNextToSensitivity()
    {
        if (s_cloningMinimapRow || setting != SettingKind.LookSensitivity)
            return;

        Transform parent = transform.parent;
        if (parent == null || parent.Find(MinimapZoomRowName) != null)
            return;

        GameObject clone;
        s_cloningMinimapRow = true;
        try
        {
            clone = Instantiate(gameObject, parent, false);
        }
        finally
        {
            s_cloningMinimapRow = false;
        }

        clone.name = MinimapZoomRowName;
        clone.transform.SetSiblingIndex(transform.GetSiblingIndex() + 1);

        foreach (LocalizedText text in clone.GetComponentsInChildren<LocalizedText>(true))
            text.SetKey("settings.minimap_zoom");

        GameSettingsSliderUI ui = clone.GetComponent<GameSettingsSliderUI>();
        if (ui != null)
        {
            ui.setting = SettingKind.MinimapZoom;
            // 複製時の OnEnable は感度として走っている。種類を変えたので取り直す。
            if (ui.isActiveAndEnabled)
            {
                ui.OnDisable();
                ui.OnEnable();
            }
        }
    }

    void OnEnable()
    {
        if (!ValidateReferences())
            return;

        // Ensure slider range matches the setting type
        if (setting == SettingKind.LookSensitivity)
        {
            slider.minValue = GameSettings.LookSensitivityMin;
            slider.maxValue = 2f;
            slider.value = 1f; // 100% を標準とする
        }
        else if (setting == SettingKind.MinimapZoom)
        {
            slider.minValue = GameSettings.MinimapZoomMin;
            slider.maxValue = GameSettings.MinimapZoomMax;
        }
        else
        {
            slider.minValue = 0f;
            slider.maxValue = 1f;
        }
        // Register value change callback
        slider.onValueChanged.RemoveListener(OnSliderChanged);
        slider.onValueChanged.AddListener(OnSliderChanged);
        GameSettings.MasterVolumeChanged += OnMasterVolumeChanged;
        GameSettings.BgmVolumeChanged += OnBgmVolumeChanged;
        GameSettings.SfxVolumeChanged += OnSfxVolumeChanged;
        GameSettings.LookSensitivityChanged += OnLookSensitivityChanged;
        GameSettings.MinimapZoomChanged += OnMinimapZoomChanged;
        RefreshFromSettings();

        // 子オブジェクトの Slider.OnEnable は親のこの OnEnable より後に走り、
        // シリアライズ済みの m_Value を書き戻して上の同期を潰す。
        // LateUpdate は全ての OnEnable より後なので、そこで確実に取り直す。
        pendingRefresh = true;
    }

    void LateUpdate()
    {
        if (!pendingRefresh)
            return;

        pendingRefresh = false;
        RefreshFromSettings();
    }

    void OnDisable()
    {
        if (slider != null)
            slider.onValueChanged.RemoveListener(OnSliderChanged);

        GameSettings.MasterVolumeChanged -= OnMasterVolumeChanged;
        GameSettings.BgmVolumeChanged -= OnBgmVolumeChanged;
        GameSettings.SfxVolumeChanged -= OnSfxVolumeChanged;
        GameSettings.LookSensitivityChanged -= OnLookSensitivityChanged;
        GameSettings.MinimapZoomChanged -= OnMinimapZoomChanged;
    }

    void OnMinimapZoomChanged(float _)
    {
        if (setting == SettingKind.MinimapZoom)
            RefreshFromSettings();
    }

    bool ValidateReferences()
    {
        if (slider != null)
            return true;

        Debug.LogError("[GameSettingsSliderUI] slider が未設定です。", this);
        return false;
    }

    void OnMasterVolumeChanged(float _)
    {
        if (setting == SettingKind.MasterVolume)
            RefreshFromSettings();
    }

    void OnBgmVolumeChanged(float _)
    {
        if (setting == SettingKind.BgmVolume)
            RefreshFromSettings();
    }

    void OnSfxVolumeChanged(float _)
    {
        if (setting == SettingKind.SfxVolume)
            RefreshFromSettings();
    }

    void OnLookSensitivityChanged(float _)
    {
        if (setting == SettingKind.LookSensitivity)
            RefreshFromSettings();
    }

    void OnSliderChanged(float value)
    {
        if (suppressCallback)
            return;

        switch (setting)
        {
            case SettingKind.MasterVolume:
                GameSettings.SetMasterVolume(value);
                break;
            case SettingKind.BgmVolume:
                GameSettings.SetBgmVolume(value);
                break;
            case SettingKind.SfxVolume:
                GameSettings.SetSfxVolume(value);
                break;
            case SettingKind.LookSensitivity:
                GameSettings.SetLookSensitivity(value);
                break;
            case SettingKind.MinimapZoom:
                // 5% 刻みに丸める（ラベルと保存値をそろえる）
                value = Mathf.Round(value * 20f) / 20f;
                GameSettings.SetMinimapZoom(value);
                break;
        }

        UpdateValueLabel(value);
    }

    void RefreshFromSettings()
    {
        if (slider == null)
            return;

        float value;
        switch (setting)
        {
            case SettingKind.MasterVolume:
                value = GameSettings.MasterVolume;
                break;
            case SettingKind.BgmVolume:
                value = GameSettings.BgmVolume;
                break;
            case SettingKind.SfxVolume:
                value = GameSettings.SfxVolume;
                break;
            case SettingKind.MinimapZoom:
                value = GameSettings.MinimapZoom;
                break;
            default:
                value = GameSettings.LookSensitivity;
                break;
        }

        suppressCallback = true;
        slider.SetValueWithoutNotify(value);
        suppressCallback = false;
        UpdateValueLabel(value);
    }

    void UpdateValueLabel(float value)
    {
        if (valueLabel == null)
            return;

        int pct = Mathf.RoundToInt(value * 100f);

        // 「（標準）」を直書きすると、英語表示のときだけ日本語の括弧が残る。
        if ((setting == SettingKind.LookSensitivity || setting == SettingKind.MinimapZoom) && pct == 100)
            valueLabel.text = $"100%{GameStrings.Get("settings.value_default_suffix")}";
        else
            valueLabel.text = $"{pct}%";
    }
}
