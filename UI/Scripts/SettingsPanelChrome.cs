using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 設定パネルの外枠（暗幕背景・Valorant 風フルスクリーン近傍ダイアログ・戻るボタン）。
/// Hierarchy を手置きし、実行時は検証と最小限のスクロール制限のみ行う。
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsPanelChrome : MonoBehaviour
{
    public const float DimOverlayAlpha = SettingsPanelTheme.DimOverlayAlpha;

    [Header("Shell")]
    [SerializeField] Image dimOverlay;
    [SerializeField] RectTransform settingsDialog;
    [SerializeField] Button backButton;

    [Header("Behaviour")]
    [Tooltip("ON のときだけ SettingsPanelLayout で寸法を上書きする（通常は OFF）")]
    [SerializeField] bool enforceRuntimeLayout;

    public Image DimOverlay => dimOverlay;
    public RectTransform SettingsDialog => settingsDialog;
    public Button BackButton => backButton;
    public bool EnforceRuntimeLayout => enforceRuntimeLayout;

    void Awake()
    {
        ResolveReferencesIfNeeded();
    }

    public void ResolveReferencesIfNeeded()
    {
        if (dimOverlay == null)
            dimOverlay = GetComponent<Image>();

        if (settingsDialog == null)
        {
            Transform dialog = transform.Find("SettingsDialog");
            if (dialog != null)
                settingsDialog = dialog as RectTransform;
        }

        if (backButton == null && settingsDialog != null)
        {
            Transform tabBar = settingsDialog.Find("TabBar");
            Transform back = tabBar != null ? tabBar.Find("BackButton") : null;
            back ??= settingsDialog.Find("Header/BackButton");
            back ??= settingsDialog.Find("BackButton");
            if (back != null)
                backButton = back.GetComponent<Button>();
        }
    }

    public bool ValidateReferences(bool logErrors = true)
    {
        ResolveReferencesIfNeeded();

        bool ok = true;
        if (dimOverlay == null)
        {
            if (logErrors)
                Debug.LogError("[SettingsPanelChrome] dimOverlay（SettingsPanel 直下の Image）が未設定です。", this);
            ok = false;
        }

        if (settingsDialog == null)
        {
            if (logErrors)
                Debug.LogError("[SettingsPanelChrome] settingsDialog（SettingsDialog）が未設定です。メニュー RogueAI/UI/Setup Settings Panel Shell を実行してください。", this);
            ok = false;
        }

        if (backButton == null)
        {
            if (logErrors)
                Debug.LogWarning("[SettingsPanelChrome] backButton が未設定です。", this);
        }

        return ok;
    }

    public void ApplyShell()
    {
        ResolveReferencesIfNeeded();
        ApplyDimOverlay();
        ApplyDialogColorsOnly();

        if (enforceRuntimeLayout)
        {
            ApplyDialogBounds();
            SettingsPanelLayout.ApplyShell(transform);
        }
    }

    void ApplyDialogColorsOnly()
    {
        if (settingsDialog == null)
            return;

        Image dialogImage = settingsDialog.GetComponent<Image>();
        if (dialogImage != null)
            dialogImage.color = SettingsPanelTheme.DialogBackground;
    }

    void ApplyDimOverlay()
    {
        if (dimOverlay == null)
            return;

        RectTransform overlayRt = dimOverlay.rectTransform;
        overlayRt.anchorMin = Vector2.zero;
        overlayRt.anchorMax = Vector2.one;
        overlayRt.offsetMin = Vector2.zero;
        overlayRt.offsetMax = Vector2.zero;

        dimOverlay.raycastTarget = true;
        dimOverlay.color = SettingsPanelTheme.DimOverlay;
    }

    void ApplyDialogBounds()
    {
        if (settingsDialog == null)
            return;

        settingsDialog.anchorMin = Vector2.zero;
        settingsDialog.anchorMax = Vector2.one;
        settingsDialog.pivot = new Vector2(0.5f, 0.5f);
        settingsDialog.offsetMin = new Vector2(
            SettingsPanelTheme.DialogMarginLeft,
            SettingsPanelTheme.DialogMarginBottom);
        settingsDialog.offsetMax = new Vector2(
            -SettingsPanelTheme.DialogMarginRight,
            -SettingsPanelTheme.DialogMarginTop);

        Image dialogImage = settingsDialog.GetComponent<Image>();
        if (dialogImage != null)
            dialogImage.color = SettingsPanelTheme.DialogBackground;
    }
}

