using UnityEngine;
using UnityEngine.UI;

/// <summary>タイトル画面の設定パネル開閉。SettingsPanel はシーンに手置きする。</summary>
[DisallowMultipleComponent]
public sealed class TitleSettingsPanelUI : MonoBehaviour, IUiPadFocusProvider
{
    /// <summary>閉じるボタンとして受け付ける名前。プレハブ側の揺れを吸収する。</summary>
    static readonly string[] CloseButtonNames = { "CloseButton", "BackButton", "MenuButton" };

    [SerializeField] GameObject panelRoot;
    [SerializeField] Button closeButton;

    bool _closeButtonWired;

    public bool IsOpen
    {
        get
        {
            EnsurePanelRoot();
            return panelRoot != null && panelRoot.activeSelf;
        }
    }

    public GameObject PanelRoot
    {
        get
        {
            EnsurePanelRoot();
            return panelRoot;
        }
    }

    public Selectable GetDefaultFocusSelectable()
    {
        EnsurePanelRoot();
        if (panelRoot == null)
            return null;

        SettingsPanelController controller = panelRoot.GetComponent<SettingsPanelController>();
        if (controller != null)
            return controller.GetDefaultFocusSelectable();

        SettingsMenuPanel menuPanel = panelRoot.GetComponentOrNull<SettingsMenuPanel>()
            ?? panelRoot.GetComponentInChildren<SettingsMenuPanel>(true);
        return menuPanel != null ? menuPanel.GetDefaultFocusSelectable() : null;
    }

    /// <summary>Inspector 未設定でも動くよう、外部から Panel Root を差し込む。</summary>
    public void Configure(GameObject root)
    {
        if (root == null)
            return;

        panelRoot = root;
        _closeButtonWired = false;
        EnsurePanelRoot();
    }

    void Awake() => EnsurePanelRoot();

    /// <summary>
    /// Panel Root と閉じるボタンを遅延解決する。
    /// AddComponent が非アクティブな GameObject に対して行われると Awake が走らないため、
    /// 開閉のたびに解決を試みる。
    /// </summary>
    void EnsurePanelRoot()
    {
        if (panelRoot == null)
        {
            if (gameObject.name == "SettingsPanel")
                panelRoot = gameObject;
            else
            {
                Transform found = FindDeepChild(transform, "SettingsPanel");
                if (found != null)
                    panelRoot = found.gameObject;
            }
        }

        if (panelRoot == null)
            return;

        if (closeButton == null)
            closeButton = FindCloseButton(panelRoot.transform);

        WireCloseButton();
    }

    public void OpenPanel()
    {
        EnsurePanelRoot();
        if (panelRoot == null)
        {
            Debug.LogError("[TitleSettingsPanelUI] Panel Root が未設定です。SettingsPanel を割り当ててください。", this);
            return;
        }

        SettingsPanelController controller = panelRoot.GetComponent<SettingsPanelController>();
        if (controller != null)
        {
            controller.Open();
            EnsurePanelRoot();
            return;
        }

        panelRoot.SetActive(true);
        SettingsPanelBootstrap.Prepare(panelRoot.transform);
        panelRoot.GetComponent<SettingsMenuPanel>()?.ShowPlayPanel();
        panelRoot.transform.SetAsLastSibling();
        UiCursorPolicy.ApplyMenuCursor();

        // アクティブ化で初めて掴めるようになる参照をここで拾い直す。
        EnsurePanelRoot();
    }

    public void ClosePanel()
    {
        EnsurePanelRoot();
        if (panelRoot == null)
            return;

        SettingsPanelController controller = panelRoot.GetComponent<SettingsPanelController>();
        if (controller != null)
        {
            controller.Close();
            UiCursorPolicy.ApplyMenuCursor();
            return;
        }

        panelRoot.SetActive(false);
        UiCursorPolicy.ApplyMenuCursor();
    }

    void WireCloseButton()
    {
        if (closeButton == null || _closeButtonWired)
            return;

        closeButton.onClick.RemoveListener(ClosePanel);
        closeButton.onClick.AddListener(ClosePanel);
        _closeButtonWired = true;
    }

    static Button FindCloseButton(Transform root)
    {
        if (root == null)
            return null;

        for (int i = 0; i < CloseButtonNames.Length; i++)
        {
            Transform found = FindDeepChild(root, CloseButtonNames[i]);
            Button button = found != null ? found.GetComponent<Button>() : null;
            if (button != null)
                return button;
        }

        return null;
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
}
