using System;

using UnityEngine;

using UnityEngine.Serialization;

using UnityEngine.UI;



/// <summary>

/// Valorant 風設定メニュー。上部横タブ + コンテンツ。パッドは L1/R1 でタブ切替。

/// </summary>

public class SettingsMenuPanel : MonoBehaviour, IUiPadFocusProvider

{

    [Header("Content Panels")]

    [FormerlySerializedAs("playPanel")]

    [SerializeField] GameObject generalPanel;

    [SerializeField] GameObject keyMousePanel;

    [SerializeField] GameObject controllerPanel;

    [SerializeField] GameObject videoPanel;

    [SerializeField] GameObject audioPanel;



    [Header("Tab Buttons")]

    [FormerlySerializedAs("playTabButton")]

    [SerializeField] Button generalTabButton;

    [SerializeField] Button keyMouseTabButton;

    [SerializeField] Button controllerTabButton;

    [SerializeField] Button videoTabButton;

    [SerializeField] Button audioButton;



    [Header("Chrome")]

    [SerializeField] Button backButton;

    [SerializeField] Button closeButton;



    // タブの並び順。RebuildTabEntries と ShowXxxPanel の両方がこれを使う。
    // ここを変えれば表示順と添字が同時に変わるので、ずれようがない。
    const int TabIndexGeneral = 0;
    const int TabIndexAudio = 1;
    const int TabIndexKeyMouse = 2;
    const int TabIndexController = 3;
    const int TabIndexVideo = 4;
    const int TabCount = 5;

    TabEntry[] _tabs;

    int _activeTabIndex;

    Button _activeTabButton;



    struct TabEntry

    {

        public Button Button;

        public GameObject Panel;

        public Action Show;

        public SettingsTabButtonUI Visual;

    }



    void Awake()

    {

        RebuildTabEntries();

        // ホイールの速さと右端のスクロールバー（つまみのドラッグ）。
        SettingsScrollAssist.EnsureUnder(transform);

    }



    void OnDisable() => _tabButtonsWired = false;



    void OnEnable()

    {

        _tabButtonsWired = false;

        // 見た目の底上げ・足した行と「画面」タブ（2026-11-14）。場面の読み込みを待たず、開く時に必ず付ける
        SettingsPanelPolish.EnsureOn(this);

        RebuildTabEntries();

        ValidateReferences(logErrors: false);

        // 開くたびに一度だけ組み直す。以降のタブ切替では使い回す。
        WireTabButtonsForced();

        ShowGeneralPanel();



        // マウス/キーボード・コントローラーとも、キーコンフィグ対応済み。

    }



    void RebuildTabEntries()

    {

        _tabs = new TabEntry[TabCount];
        _tabs[TabIndexGeneral] = new TabEntry { Button = generalTabButton, Panel = generalPanel, Show = ShowGeneralPanel, Visual = GetTabVisual(generalTabButton) };
        _tabs[TabIndexAudio] = new TabEntry { Button = audioButton, Panel = audioPanel, Show = ShowAudioPanel, Visual = GetTabVisual(audioButton) };
        _tabs[TabIndexKeyMouse] = new TabEntry { Button = keyMouseTabButton, Panel = keyMousePanel, Show = ShowKeyMousePanel, Visual = GetTabVisual(keyMouseTabButton) };
        _tabs[TabIndexController] = new TabEntry { Button = controllerTabButton, Panel = controllerPanel, Show = ShowControllerPanel, Visual = GetTabVisual(controllerTabButton) };
        _tabs[TabIndexVideo] = new TabEntry { Button = videoTabButton, Panel = videoPanel, Show = ShowVideoPanel, Visual = GetTabVisual(videoTabButton) };

    }



    static SettingsTabButtonUI GetTabVisual(Button button) =>

        button != null ? button.GetComponent<SettingsTabButtonUI>() : null;



    public Selectable GetDefaultFocusSelectable()

    {

        if (_activeTabButton != null)

            return _activeTabButton;



        TabEntry tab = GetActiveTab();

        if (tab.Button != null)

            return tab.Button;



        return generalTabButton;

    }



    public void ShowPreviousTab()

    {

        if (_tabs == null || _tabs.Length == 0)

            return;



        int next = _activeTabIndex - 1;

        if (next < 0)

            next = _tabs.Length - 1;



        ShowTabAtIndex(next, -1);

    }



    public void ShowNextTab()

    {

        if (_tabs == null || _tabs.Length == 0)

            return;



        int next = (_activeTabIndex + 1) % _tabs.Length;

        ShowTabAtIndex(next);

    }



    void ShowTabAtIndex(int index, int direction = 1)

    {

        if (_tabs == null || _tabs.Length == 0)

            return;



        for (int attempt = 0; attempt < _tabs.Length; attempt++)

        {

            // 空のタブ（ビデオなど）は飛ばす。戻る操作では前方向ではなく後ろ方向へ探す。
            int wrapped = ((index + attempt * direction) % _tabs.Length + _tabs.Length) % _tabs.Length;

            TabEntry entry = _tabs[wrapped];

            if (entry.Show == null || entry.Panel == null || entry.Button == null)

                continue;



            entry.Show.Invoke();

            return;

        }

    }



    public bool ValidateReferences(bool logErrors = true)

    {

        ResolveReferencesIfNeeded();



        bool ok = true;

        if (generalPanel == null)

        {

            if (logErrors)

                Debug.LogError("[SettingsMenuPanel] generalPanel が未設定です。", this);

            ok = false;

        }



        if (generalTabButton == null || audioButton == null)

        {

            if (logErrors)

                Debug.LogError("[SettingsMenuPanel] generalTabButton / audioButton が未設定です。", this);

            ok = false;

        }



        if (keyMousePanel == null || controllerPanel == null || videoPanel == null || audioPanel == null)

        {

            if (logErrors)

                Debug.LogWarning("[SettingsMenuPanel] コンテンツパネルの参照が不足しています。", this);

        }



        if (keyMouseTabButton == null || controllerTabButton == null || videoTabButton == null)

        {

            if (logErrors)

                Debug.LogWarning("[SettingsMenuPanel] タブボタンの参照が不足しています。", this);

        }



        return ok;

    }



    /// <summary>
    /// タブの配線は**開いている間ずっと同じ**。タブを切り替えるたびに
    /// 参照解決・見た目の作り直し・リスナ再登録まで走らせると、L1/R1 の連打が目に見えて重くなる。
    /// 一度組んだら閉じるまで持ち越す。
    /// </summary>
    bool _tabButtonsWired;

    public void WireTabButtons()

    {

        if (_tabButtonsWired)

            return;

        _tabButtonsWired = true;

        WireTabButtonsForced();

    }



    public void WireTabButtonsForced()

    {

        _tabButtonsWired = true;

        ResolveReferencesIfNeeded();

        // SettingsTabButtonUI はここで付く。**先に付けてから**タブ表を作らないと
        // TabEntry.Visual が毎回 null のままになり、表に持たせた意味が無くなる。
        EnsureSettingsChromeButtons();

        RebuildTabEntries();

        EnsureCloseButton(closeButton);



        BindTab(generalTabButton, ShowGeneralPanel);

        BindTab(keyMouseTabButton, ShowKeyMousePanel);

        BindTab(controllerTabButton, ShowControllerPanel);

        BindTab(videoTabButton, ShowVideoPanel);

        BindTab(audioButton, ShowAudioPanel);

    }



    static void BindTab(Button button, UnityEngine.Events.UnityAction action)

    {

        if (button == null || action == null)

            return;



        button.onClick.RemoveListener(action);

        button.onClick.AddListener(action);

    }



    void EnsureSettingsChromeButtons()

    {

        EnsureTabButton(backButton);

        EnsureTabButton(generalTabButton);

        EnsureTabButton(keyMouseTabButton);

        EnsureTabButton(controllerTabButton);

        EnsureTabButton(videoTabButton);

        EnsureTabButton(audioButton);

    }



    static void EnsureCloseButton(Button button)

    {

        if (button == null)

            return;



        button.transition = Selectable.Transition.None;

        if (button.GetComponent<SettingsPanelCloseButtonUI>() == null)

            button.gameObject.AddComponent<SettingsPanelCloseButtonUI>();

    }



    static void EnsureTabButton(Button button)

    {

        if (button == null)

            return;



        button.transition = Selectable.Transition.None;

        if (button.GetComponent<SettingsTabButtonUI>() == null)

            button.gameObject.AddComponent<SettingsTabButtonUI>();

    }



    void ResolveReferencesIfNeeded()

    {

        if (backButton == null)

        {

            SettingsPanelChrome chrome = this.GetComponentOrNull<SettingsPanelChrome>()

                ?? GetComponentInParent<SettingsPanelChrome>();

            if (chrome != null)

            {

                chrome.ResolveReferencesIfNeeded();

                backButton = chrome.BackButton;

            }

        }



        Transform settingsRoot = FindSettingsPanelRootTransform();

        if (settingsRoot == null)

            return;



        generalPanel ??= FindPanelObject(settingsRoot, "GeneralPanel")

            ?? FindPanelObject(settingsRoot, "PlayPanel");

        keyMousePanel ??= FindPanelObject(settingsRoot, "KeyMousePanel");

        controllerPanel ??= FindPanelObject(settingsRoot, "ControllerPanel");

        videoPanel ??= FindPanelObject(settingsRoot, "VideoPanel");

        audioPanel ??= FindPanelObject(settingsRoot, "AudioPanel");



        generalTabButton ??= FindTabButton(settingsRoot, "GeneralTabButton")

            ?? FindTabButton(settingsRoot, "PlayTabButton");

        keyMouseTabButton ??= FindTabButton(settingsRoot, "KeyMouseTabButton");

        controllerTabButton ??= FindTabButton(settingsRoot, "ControllerTabButton");

        videoTabButton ??= FindTabButton(settingsRoot, "VideoTabButton");

        audioButton ??= FindTabButton(settingsRoot, "AudioButton")

            ?? FindTabButton(settingsRoot, "AudioTabButton");

        backButton ??= FindTabButton(settingsRoot, "BackButton");

        closeButton ??= FindCloseButton(settingsRoot);

    }



    static Button FindCloseButton(Transform settingsRoot)

    {

        Transform close = FindDeepChild(settingsRoot, "CloseButton");

        return close != null ? close.GetComponent<Button>() : null;

    }



    static GameObject FindPanelObject(Transform settingsRoot, string panelName)

    {

        Transform panel = FindDeepChild(settingsRoot, panelName);

        return panel != null ? panel.gameObject : null;

    }



    static Button FindTabButton(Transform settingsRoot, string objectName)

    {

        Transform tabBar = FindTabBar(settingsRoot);

        if (tabBar != null)

        {

            Transform inBar = tabBar.Find(objectName);

            if (inBar == null && objectName == "AudioButton")

                inBar = tabBar.Find("AudioTabButton");



            if (inBar == null)

                inBar = FindTabByAlias(tabBar, objectName);



            if (inBar != null)

                return inBar.GetComponent<Button>();

        }



        Transform tab = FindDeepChild(settingsRoot, objectName);

        if (tab == null)

            tab = FindDeepChildByAlias(settingsRoot, objectName);

        return tab != null ? tab.GetComponent<Button>() : null;

    }



    static Transform FindTabBar(Transform settingsRoot)

    {

        Transform dialog = FindDeepChild(settingsRoot, "SettingsDialog");

        if (dialog == null)

            return FindDeepChild(settingsRoot, "TabBar");



        Transform tabBar = dialog.Find("TabBar");

        if (tabBar != null)

            return tabBar;



        for (int i = 0; i < dialog.childCount; i++)

        {

            Transform child = dialog.GetChild(i);

            if (string.Equals(child.name, "tabbar", System.StringComparison.OrdinalIgnoreCase))

                return child;

        }



        return null;

    }



    static Transform FindTabByAlias(Transform tabBar, string canonicalName)

    {

        foreach (string alias in GetTabAliases(canonicalName))

        {

            Transform tab = tabBar.Find(alias);

            if (tab != null)

                return tab;

        }



        for (int i = 0; i < tabBar.childCount; i++)

        {

            Transform child = tabBar.GetChild(i);

            foreach (string alias in GetTabAliases(canonicalName))

            {

                if (child.name == alias)

                    return child;

            }

        }



        return null;

    }



    static Transform FindDeepChildByAlias(Transform parent, string canonicalName)

    {

        foreach (string alias in GetTabAliases(canonicalName))

        {

            Transform found = FindDeepChild(parent, alias);

            if (found != null)

                return found;

        }



        return null;

    }



    static string[] GetTabAliases(string canonicalName) => canonicalName switch

    {

        "GeneralTabButton" or "PlayTabButton" => new[] { "normal", "一般", "PlayTabButton" },

        "KeyMouseTabButton" => new[] { "マウスキーボード", "マウス/キーボード" },

        "ControllerTabButton" => new[] { "コントローラー" },

        "VideoTabButton" => new[] { "ビデオ" },

        "AudioButton" or "AudioTabButton" => new[] { "オーディオ", "AudioTabButton" },

        _ => System.Array.Empty<string>(),

    };



    static Transform FindDeepChild(Transform parent, string objectName)

    {

        if (parent == null || string.IsNullOrEmpty(objectName))

            return null;



        for (int i = 0; i < parent.childCount; i++)

        {

            Transform c = parent.GetChild(i);

            if (c.name == objectName)

                return c;



            Transform nested = FindDeepChild(c, objectName);

            if (nested != null)

                return nested;

        }



        return null;

    }



    public void ShowGeneralPanel() => ShowPanel(TabIndexGeneral);

    public void ShowKeyMousePanel() => ShowPanel(TabIndexKeyMouse);

    public void ShowControllerPanel() => ShowPanel(TabIndexController);

    public void ShowVideoPanel() => ShowPanel(TabIndexVideo);

    /// <summary>
    /// 実行時に作った「画面」タブを入れる（2026-11-14 SettingsPanelPolish）。前はリフレクションで private の欄を書き換えていたが、
    /// 名前が変わると黙って消えるので、ここを入口にした。
    /// </summary>
    public void RegisterVideoTab(GameObject panel, Button tab)
    {
        videoPanel = panel;
        videoTabButton = tab;
        RebuildTabEntries();
        WireTabButtonsForced();
    }

    public void ShowAudioPanel() => ShowPanel(TabIndexAudio);



    /// <summary>旧名互換。</summary>

    public void ShowPlayPanel() => ShowGeneralPanel();



    public void NotifyTabFocused(Button tabButton)

    {

        if (tabButton == null || _tabs == null)

            return;



        for (int i = 0; i < _tabs.Length; i++)

        {

            if (_tabs[i].Button != tabButton)

                continue;



            if (i != _activeTabIndex)

                ShowPanel(i);

            return;

        }

    }



    void ShowPanel(int index)

    {

        ValidateReferences(logErrors: false);

        WireTabButtons();

        SetAllPanelsInactive();



        if (_tabs == null || index < 0 || index >= _tabs.Length)

            return;



        TabEntry entry = _tabs[index];

        if (entry.Panel == null)

            return;



        _activeTabIndex = index;

        _activeTabButton = entry.Button;

        entry.Panel.SetActive(true);

        UpdateTabVisuals();

        FocusSettingsContent(entry.Panel, entry.Button);

    }



    void UpdateTabVisuals()

    {

        if (_tabs == null)

            return;



        for (int i = 0; i < _tabs.Length; i++)

        {

            SettingsTabButtonUI visual = _tabs[i].Visual;

            if (visual == null && _tabs[i].Button != null)

                visual = _tabs[i].Button.GetComponent<SettingsTabButtonUI>();



            visual?.SetActiveTab(i == _activeTabIndex);

        }

    }



    TabEntry GetActiveTab()

    {

        if (_tabs == null || _tabs.Length == 0)

            return default;



        if (_activeTabIndex >= 0 && _activeTabIndex < _tabs.Length)

            return _tabs[_activeTabIndex];



        return _tabs[0];

    }



    void FocusSettingsContent(GameObject activePanel, Button activeTab)

    {

        WireGamepadNavigation(activePanel, activeTab);

        Selectable focus = activeTab != null ? activeTab : generalTabButton;

        UiInputMode.FocusOrClear(null, focus);

    }



    void WireGamepadNavigation(GameObject activePanel, Button activeTab)

    {

        Selectable firstInPanel = FindFirstSelectableInPanel(activePanel);

        Selectable tabDown = firstInPanel ?? generalTabButton;



        var tabChain = new System.Collections.Generic.List<Button>();

        TryAddTabButton(tabChain, generalTabButton);

        TryAddTabButton(tabChain, keyMouseTabButton);

        TryAddTabButton(tabChain, controllerTabButton);

        TryAddTabButton(tabChain, videoTabButton);

        TryAddTabButton(tabChain, audioButton);



        Selectable leftOfFirst = closeButton != null ? closeButton : backButton;



        WireTabNavigation(closeButton, null, tabChain.Count > 0 ? tabChain[0] : null, tabDown);

        WireTabNavigation(backButton, null, tabChain.Count > 0 ? tabChain[0] : null, tabDown);



        for (int i = 0; i < tabChain.Count; i++)

        {

            Selectable left = i == 0 ? leftOfFirst : tabChain[i - 1];

            Selectable right = i < tabChain.Count - 1 ? tabChain[i + 1] : null;

            WireTabNavigation(tabChain[i], left, right, tabDown);

        }



        WirePanelRowNavigation(activePanel, activeTab);

    }



    static void TryAddTabButton(System.Collections.Generic.List<Button> chain, Button button)

    {

        if (button != null)

            chain.Add(button);

    }



    void WirePanelRowNavigation(GameObject activePanel, Button activeTab)

    {

        if (activePanel == null)

            return;



        SettingsRowNav[] rows = activePanel.GetComponentsInChildren<SettingsRowNav>(true);

        if (rows.Length == 0)

        {

            WireLegacyPanelVerticalChain(activePanel, activeTab);

            return;

        }



        Array.Sort(rows, (a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));



        for (int i = 0; i < rows.Length; i++)

        {

            Selectable up = i > 0 ? rows[i - 1].GetRowFocusSelectable() : activeTab;

            Selectable down = i < rows.Length - 1 ? rows[i + 1].GetRowFocusSelectable() : null;

            WireRowSelectables(rows[i], up, down);

        }

    }



    static void WireRowSelectables(SettingsRowNav row, Selectable up, Selectable down)

    {

        if (row == null)

            return;



        // パッドの移動単位は**行**。行の中の選択肢ボタン（日本語 / English 等）まで
        // 上下チェーンに入れると、そこへ焦点が落ちた時点で左右の転送（SettingsRowNav.OnMove）が
        // 効かなくなり、さらに各設定 UI が再描画のたびに navigation を None へ書き戻すので
        // **チェーンが切れて入力が丸ごと死ぬ。** 行だけを繋ぎ、中の子は None に固定する。
        Selectable rowFocus = row.GetRowFocusSelectable();

        Selectable[] selectables = row.GetComponentsInChildren<Selectable>(true);

        for (int i = 0; i < selectables.Length; i++)

        {

            Selectable selectable = selectables[i];

            if (selectable == null)

                continue;



            if (selectable != rowFocus)

            {

                Navigation childNav = selectable.navigation;

                childNav.mode = Navigation.Mode.None;

                selectable.navigation = childNav;

                continue;

            }



            Navigation nav = selectable.navigation;

            nav.mode = Navigation.Mode.Explicit;

            nav.selectOnUp = up;

            nav.selectOnDown = down;

            selectable.navigation = nav;

        }



        // 行そのものには色を持たない（targetGraphic 未設定・highlightImage も 1 行だけ）ものが多い。

        // 行が焦点の単位になった以上、**どの行に居るか**を出さないと動かした手応えが無い。

        if (rowFocus != null && rowFocus.GetComponent<UiGamepadSelectionFeedback>() == null)

            rowFocus.gameObject.AddComponent<UiGamepadSelectionFeedback>();

    }



    static void WireLegacyPanelVerticalChain(GameObject panel, Button activeTab)

    {

        Selectable firstInPanel = FindFirstSelectableInPanel(panel);

        if (firstInPanel == null)

            return;



        var chain = new System.Collections.Generic.List<Selectable>();

        Selectable[] selectables = panel.GetComponentsInChildren<Selectable>(true);

        for (int i = 0; i < selectables.Length; i++)

        {

            Selectable selectable = selectables[i];

            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)

                continue;



            chain.Add(selectable);

        }



        for (int i = 0; i < chain.Count; i++)

        {

            Selectable selectable = chain[i];

            Navigation nav = selectable.navigation;

            nav.mode = Navigation.Mode.Explicit;

            nav.selectOnUp = i == 0 ? activeTab : chain[i - 1];

            nav.selectOnDown = i == chain.Count - 1 ? null : chain[i + 1];

            selectable.navigation = nav;

        }

    }



    static void WireTabNavigation(Button tab, Selectable left, Selectable right, Selectable down)

    {

        if (tab == null)

            return;



        Navigation nav = tab.navigation;

        nav.mode = Navigation.Mode.Explicit;

        nav.selectOnLeft = left;

        nav.selectOnRight = right;

        nav.selectOnDown = down;

        nav.selectOnUp = null;

        tab.navigation = nav;

    }



    static Selectable FindFirstSelectableInPanel(GameObject panel)

    {

        if (panel == null)

            return null;



        Selectable[] selectables = panel.GetComponentsInChildren<Selectable>(true);

        for (int i = 0; i < selectables.Length; i++)

        {

            Selectable selectable = selectables[i];

            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)

                continue;



            return selectable;

        }



        return null;

    }



    void SetAllPanelsInactive()

    {

        if (generalPanel != null) generalPanel.SetActive(false);

        if (keyMousePanel != null) keyMousePanel.SetActive(false);

        if (controllerPanel != null) controllerPanel.SetActive(false);

        if (videoPanel != null) videoPanel.SetActive(false);

        if (audioPanel != null) audioPanel.SetActive(false);

    }



    /// <summary>旧名。Unity の OnClick 互換のため残す。</summary>

    public void ClosePlayPanel() => ShowAudioPanel();



    Transform FindSettingsPanelRootTransform()

    {

        Transform t = transform;

        if (t.name == "SettingsPanel")

            return t;



        for (Transform p = t.parent; p != null; p = p.parent)

        {

            if (p.name == "SettingsPanel")

                return p;

        }



        return t;

    }

}


