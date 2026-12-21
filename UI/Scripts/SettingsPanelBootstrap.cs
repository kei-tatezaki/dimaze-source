using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 設定パネル表示前の最小配線。UI の生成はしない。
/// </summary>
public static class SettingsPanelBootstrap
{
    public static void Prepare(Transform settingsRoot) => PrepareShell(settingsRoot);

    public static void PrepareShell(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        SettingsPanelChrome chrome = settingsRoot.GetComponent<SettingsPanelChrome>();
        if (chrome != null)
        {
            chrome.ValidateReferences(logErrors: false);
            chrome.ApplyShell();
        }

        SettingsMenuPanel menuPanel = settingsRoot.GetComponentOrNull<SettingsMenuPanel>()
            ?? settingsRoot.GetComponentInChildren<SettingsMenuPanel>(true);
        menuPanel?.ValidateReferences(logErrors: false);
        menuPanel?.WireTabButtons();

        DisablePanelBackgroundRaycasts(settingsRoot);

        if (chrome != null && chrome.EnforceRuntimeLayout)
            SettingsPanelLayout.Apply(settingsRoot);
    }

    static void DisablePanelBackgroundRaycasts(Transform settingsRoot)
    {
        if (settingsRoot == null)
            return;

        DisableBackgroundRaycast(settingsRoot, "GeneralPanel");
        DisableBackgroundRaycast(settingsRoot, "PlayPanel");
        DisableBackgroundRaycast(settingsRoot, "KeyMousePanel");
        DisableBackgroundRaycast(settingsRoot, "ControllerPanel");
        DisableBackgroundRaycast(settingsRoot, "VideoPanel");
        DisableBackgroundRaycast(settingsRoot, "AudioPanel");
    }

    static void DisableBackgroundRaycast(Transform settingsRoot, string panelName)
    {
        Transform panel = FindDeep(settingsRoot, panelName);
        if (panel == null)
            return;

        Image panelImage = panel.GetComponent<Image>();
        if (panelImage != null)
            panelImage.raycastTarget = false;
    }

    static Transform FindDeep(Transform parent, string objectName)
    {
        if (parent == null)
            return null;

        if (parent.name == objectName)
            return parent;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform found = FindDeep(parent.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }
}
