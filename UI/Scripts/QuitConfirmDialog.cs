using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// ポーズメニューの「ゲームを終了」「タイトルに戻る」で出す確認。
///
/// <para>
/// セーブは層・拠点に入ったときだけなので（<see cref="GameSessionState.SaveCheckpoint"/>）、
/// 途中でやめるとその層（拠点）に入ってからの記録は残らない。黙って消すと
/// 「セーブが吹き飛んだ」に見えるので、やめる前に一度だけ知らせる。
/// </para>
///
/// <para>
/// 初期フォーカスは「つづける」。パッドで連打してメニューを抜けようとした人が、
/// 誤って終了しないようにする。キャンセル入力（B / Esc）でも閉じる。
/// </para>
///
/// <para>
/// 見た目はプレハブ UI/Resources/RuntimeUi/QuitConfirmDialog.prefab（位置や色はこれを直接直す）。
/// 最初の組み立ては <see cref="BakeLayout"/>（メニュー RogueAI / UI / Runtime UI Prefabs）。
/// </para>
/// </summary>
public sealed class QuitConfirmDialog : MonoBehaviour, IBakedUi
{
    /// <summary>メニューの上、ゲームオーバー演出（32760）の下。</summary>
    const int CanvasSortingOrder = 32750;

    /// <summary>開いた直後の誤爆防止（押したボタンの入力がそのまま次のボタンに入らないように）。</summary>
    const float InputLockSeconds = 0.15f;

    static QuitConfirmDialog _instance;

    public static bool IsOpen => _instance != null && _instance._open;

    [SerializeField] Canvas _canvas;
    [SerializeField] CanvasGroup _group;
    [SerializeField] TextMeshProUGUI _heading;
    [SerializeField] TextMeshProUGUI _body;
    [SerializeField] Button _confirmButton;
    [SerializeField] Button _cancelButton;
    [SerializeField] TextMeshProUGUI _confirmLabel;
    [SerializeField] TextMeshProUGUI _cancelLabel;
    [SerializeField, HideInInspector] bool _built;
    bool _wired;

    Action _onConfirm;
    Action _onCancel;
    bool _open;
    float _openedAtRealtime;

    /// <summary>
    /// 確認を出す。<paramref name="host"/> の子に作る（メニューと一緒に常駐させるため）。
    /// </summary>
    public static void Show(
        Transform host, string heading, string body, string confirmLabel, Action onConfirm, Action onCancel)
    {
        if (_instance == null)
        {
            _instance = BakedUiPrefab.Spawn<QuitConfirmDialog>(host);
            if (_instance == null)
            {
                var go = new GameObject(nameof(QuitConfirmDialog));
                if (host != null)
                    go.transform.SetParent(host, false);
                _instance = go.AddComponent<QuitConfirmDialog>();
                _instance.BakeLayout();
                _instance.WireRuntime();
            }
        }

        _instance.Open(heading, body, confirmLabel, onConfirm, onCancel);
    }

    /// <summary>開いていれば、何もせずに閉じる（シーン遷移などで取り残さないため）。</summary>
    public static void CloseIfOpen()
    {
        if (_instance != null && _instance._open)
            _instance.CloseSilently();
    }

    void Awake()
    {
        if (_built)
            WireRuntime();
    }

    /// <summary>ボタンの押したときの処理。プレハブには保存できないので実行時につなぐ。</summary>
    void WireRuntime()
    {
        if (_wired)
            return;
        _wired = true;
        _confirmButton.onClick.AddListener(OnConfirmPressed);
        _cancelButton.onClick.AddListener(OnCancelPressed);
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void Open(string heading, string body, string confirmLabel, Action onConfirm, Action onCancel)
    {
        _heading.text = heading ?? string.Empty;
        _body.text = body ?? string.Empty;
        _confirmLabel.text = confirmLabel ?? string.Empty;
        _cancelLabel.text = GameStrings.Get("quit_confirm.cancel");
        _onConfirm = onConfirm;
        _onCancel = onCancel;

        _canvas.gameObject.SetActive(true);
        StylePanelOnce();
        _group.alpha = 1f;
        _group.blocksRaycasts = true;
        _group.interactable = false;
        _open = true;
        _openedAtRealtime = Time.realtimeSinceStartup;

        UiCursorPolicy.ApplyMenuCursor();
        UiEventSystemUtility.EnsureSingleEventSystem();
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
            EventSystem.current.SetSelectedGameObject(_cancelButton.gameObject);
        }
    }

    void Update()
    {
        if (!_open)
            return;

        if (!_group.interactable && Time.realtimeSinceStartup - _openedAtRealtime >= InputLockSeconds)
            _group.interactable = true;

        if (!_group.interactable)
            return;

        if (WasCancelPressedThisFrame())
        {
            OnCancelPressed();
            return;
        }

        // パッド操作中に選択が外れたら「つづける」へ戻す。
        EventSystem es = EventSystem.current;
        if (es != null && (es.currentSelectedGameObject == null || !es.currentSelectedGameObject.activeInHierarchy))
            es.SetSelectedGameObject(_cancelButton.gameObject);
    }

    static bool WasCancelPressedThisFrame()
    {
        InputAction cancel = ProjectInputActions.UiCancel;
        if (cancel != null && cancel.WasPerformedThisFrame())
            return true;

        Keyboard keyboard = Keyboard.current;
        return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
    }

    void OnConfirmPressed()
    {
        if (!_open)
            return;

        Action action = _onConfirm;
        CloseSilently();
        action?.Invoke();
    }

    void OnCancelPressed()
    {
        if (!_open)
            return;

        Action action = _onCancel;
        CloseSilently();
        action?.Invoke();
    }

    bool _styled;

    /// <summary>
    /// 確認の枠を不透明にして真鍮の縁を付ける（2026-11-16）。前は後ろのメニューの操作一覧の字が透けて読みにくく、
    /// ほかの枠（真鍮の縁）と違ってただの黒い四角だった。焼いたプレハブは触らず、開く時に一度だけ直す。
    /// </summary>
    void StylePanelOnce()
    {
        if (_styled || _canvas == null) return;
        _styled = true;
        Transform p = _canvas.transform.Find("Panel");
        if (p == null) return;
        var img = p.GetComponent<Image>();
        if (img != null) { Color c = img.color; c.a = 1f; img.color = c; }
        if (p.GetComponent<Outline>() == null)
        {
            var o = p.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(0.95f, 0.76f, 0.3f, 0.95f);
            o.effectDistance = new Vector2(2f, 2f);
        }
        Transform dim = _canvas.transform.Find("Dim");
        var dimImg = dim != null ? dim.GetComponent<Image>() : null;
        if (dimImg != null && dimImg.color.a < 0.72f) { Color c = dimImg.color; c.a = 0.72f; dimImg.color = c; }
    }

    void CloseSilently()
    {
        _open = false;
        _onConfirm = null;
        _onCancel = null;
        _group.interactable = false;
        _group.blocksRaycasts = false;
        _canvas.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------ UI 構築

    /// <summary>見た目を組み立てる。普段はエディタで焼いたプレハブを使うので、実行時は呼ばない（プレハブが無いときの予備）。</summary>
    public void BakeLayout()
    {
        var root = new GameObject("QuitConfirmCanvas");
        root.transform.SetParent(transform, false);

        _canvas = root.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = CanvasSortingOrder;
        root.AddComponent<GraphicRaycaster>();
        UiCanvasScalerUtility.Apply(root);

        _group = root.AddComponent<CanvasGroup>();

        // 背面を暗くして、メニューへのクリックも止める。
        Image dim = CreateImage(root.transform, "Dim", new Color(0f, 0f, 0f, 0.6f));
        StretchFull(dim.rectTransform);
        dim.raycastTarget = true;

        Image panel = CreateImage(root.transform, "Panel", new Color(0.08f, 0.07f, 0.07f, 0.96f));
        RectTransform panelRect = panel.rectTransform;
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.anchoredPosition = Vector2.zero;

        var layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.spacing = 22f;
        layout.padding = new RectOffset(64, 64, 48, 48);

        var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _heading = CreateText(panel.transform, "Heading", 40f, FontStyles.Bold);
        _heading.color = new Color(0.96f, 0.94f, 0.90f, 1f);

        _body = CreateText(panel.transform, "Body", 28f, FontStyles.Normal);
        _body.color = new Color(0.80f, 0.78f, 0.74f, 1f);
        _body.lineSpacing = 12f;

        var buttons = new GameObject("Buttons");
        buttons.transform.SetParent(panel.transform, false);
        buttons.AddComponent<RectTransform>();
        var buttonsLayout = buttons.AddComponent<HorizontalLayoutGroup>();
        buttonsLayout.childAlignment = TextAnchor.MiddleCenter;
        buttonsLayout.childControlWidth = false;
        buttonsLayout.childControlHeight = false;
        buttonsLayout.childForceExpandWidth = false;
        buttonsLayout.childForceExpandHeight = false;
        buttonsLayout.spacing = 28f;
        buttonsLayout.padding = new RectOffset(0, 0, 16, 0);
        var buttonsElement = buttons.AddComponent<LayoutElement>();
        buttonsElement.preferredHeight = 84f;

        _confirmButton = CreateButton(buttons.transform, "Btn_Confirm", out _confirmLabel);
        _cancelButton = CreateButton(buttons.transform, "Btn_Cancel", out _cancelLabel);

        // 左右だけで行き来する。メニュー側のボタンへは抜けない。
        SetHorizontalNav(_confirmButton, null, _cancelButton);
        SetHorizontalNav(_cancelButton, _confirmButton, null);

        root.SetActive(false);
        _built = true;
    }

    static void SetHorizontalNav(Button button, Selectable left, Selectable right)
    {
        Navigation nav = button.navigation;
        nav.mode = Navigation.Mode.Explicit;
        nav.selectOnLeft = left;
        nav.selectOnRight = right;
        nav.selectOnUp = null;
        nav.selectOnDown = null;
        button.navigation = nav;
    }

    static Button CreateButton(Transform parent, string name, out TextMeshProUGUI label)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(300f, 68f);

        var image = go.AddComponent<Image>();
        image.color = Color.white;

        var button = go.AddComponent<Button>();
        button.targetGraphic = image;

        var colors = button.colors;
        colors.normalColor = new Color(0.16f, 0.15f, 0.14f, 0.95f);
        colors.highlightedColor = new Color(0.32f, 0.30f, 0.27f, 1f);
        colors.pressedColor = new Color(0.09f, 0.08f, 0.08f, 1f);
        colors.selectedColor = new Color(0.32f, 0.30f, 0.27f, 1f);
        colors.disabledColor = new Color(0.16f, 0.15f, 0.14f, 0.95f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        label = CreateText(go.transform, "Label", 30f, FontStyles.Normal);
        label.color = new Color(0.94f, 0.92f, 0.90f, 1f);
        StretchFull(label.rectTransform);

        return button;
    }

    static TextMeshProUGUI CreateText(Transform parent, string name, float fontSize, FontStyles style)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();

        var tmp = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
            tmp.font = TMP_Settings.defaultFontAsset;

        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        return tmp;
    }

    static Image CreateImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        var image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static void StretchFull(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }
}
