using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 1 つのバインドに対応するキーコンフィグ行。
/// [アクション名] [現在のキー（押せるセル）]
/// キーのセル自体がボタン。押すと入力待ちになり、次に押されたキーが割り当てられる。
/// </summary>
public class InputRebindRow : MonoBehaviour
{
    [SerializeField] string _actionId;
    [SerializeField] string _controlScheme;
    /// <summary>WASD のような複合バインドの構成要素名。単独バインドなら空。</summary>
    [SerializeField] string _compositePart;
    [SerializeField] string _labelKey;

    [SerializeField] TMP_Text _actionLabel;
    [SerializeField] Button _keyCell;
    [SerializeField] Image _keyCellBackground;
    [SerializeField] TMP_Text _keyLabel;

    InputActionAsset _asset;
    InputAction _action;
    int _bindingIndex = -1;
    InputActionRebindingExtensions.RebindingOperation _rebindOp;

    /// <summary>キーを待っている最中か（設定画面の Q/E でタブを替えないため。2026-11-14）。</summary>
    public bool IsListening => _rebindOp != null;

    /// <summary>どれか 1 行でもキーを待っているか。</summary>
    public static bool AnyListening
    {
        get
        {
            foreach (var r in FindObjectsByType<InputRebindRow>(FindObjectsSortMode.None))
                if (r != null && r.IsListening) return true;
            return false;
        }
    }
    Coroutine _rebindStartRoutine;
    bool _suspendedUiNavigation;

    /// <summary>入力待ちに入る前に止めたアクションを、どの経路で抜けても必ず戻すための控え。</summary>
    bool _pendingReEnable;

    static InputRebindRow _activeRebindRow;

    /// <summary>この行でパッドが掴む先。</summary>
    public Selectable PadFocusTarget => _keyCell;

    /// <summary>どこかの行でバインドが変わったとき。重複表示を全行で取り直すために使う。</summary>
    public static event Action BindingsChanged;

    /// <summary>行の外（「すべて既定に戻す」など）から全行の表示を更新させる。</summary>
    public static void NotifyBindingsChanged() => BindingsChanged?.Invoke();

    // 2026-10-13: UiTheme（墨・真鍮）に合わせた。以前は青灰色。
    static readonly Color KeyText = UiTheme.TextStrong;
    static readonly Color KeyTextConflict = new Color(0.98f, 0.55f, 0.45f, 1f);
    static readonly Color CellNormal = UiTheme.SurfaceLight;
    static readonly Color CellConflict = new Color(0.40f, 0.15f, 0.12f, 1f);
    static readonly Color CellWaiting = UiTheme.Brass;
    static readonly Color WaitingText = UiTheme.TextOnBrass;

    public void Initialize(InputActionAsset asset)
    {
        if (asset == null || string.IsNullOrEmpty(_actionId))
            return;

        if (InputRebindCatalog.IsHiddenForScheme(_actionId, _controlScheme))
        {
            gameObject.SetActive(false);
            return;
        }

        _asset = asset;
        _action = asset.FindAction(_actionId, throwIfNotFound: false);
        _bindingIndex = InputRebindCatalog.FindBindingIndex(_action, _controlScheme, _compositePart);

        if (_actionLabel != null && !string.IsNullOrEmpty(_labelKey))
            _actionLabel.text = GameStrings.Get(_labelKey);

        if (_keyCell != null)
        {
            _keyCell.onClick.RemoveListener(StartRebind);
            _keyCell.onClick.AddListener(StartRebind);

            // 行は縦に長く並ぶ。枠とスクロール追従が無いと、選ばれているセルが画面外に出る。
            if (_keyCell.GetComponent<UiGamepadSelectionFeedback>() == null)
                _keyCell.gameObject.AddComponent<UiGamepadSelectionFeedback>();
            if (_keyCell.GetComponent<UiScrollIntoViewOnSelect>() == null)
                _keyCell.gameObject.AddComponent<UiScrollIntoViewOnSelect>();
        }

        RefreshDisplay();
    }

    void OnEnable() => BindingsChanged += RefreshDisplay;

    void OnDisable()
    {
        BindingsChanged -= RefreshDisplay;
        CancelRebind();
    }

    void OnDestroy()
    {
        CleanupRebindOp();
        RestorePendingAction();
        ResumeUiNavigation();
    }

    public void RefreshDisplay()
    {
        if (_keyLabel == null || _action == null)
            return;

        if (_bindingIndex < 0 || _bindingIndex >= _action.bindings.Count)
        {
            SetCell(GameStrings.Get("controls.unassigned"), KeyText, CellNormal);
            return;
        }

        string effectivePath = _action.bindings[_bindingIndex].effectivePath;

        // パッドは "Button South" ではなく "A"、キーマウは "Up Arrow" ではなく "↑" のように出す。
        // どちらも GameStrings を通らないので、表記そのものを言語に依らない形にしてある。
        string display = _controlScheme == "Gamepad"
            ? GamepadButtonNames.FromPath(effectivePath)
            : KeyboardMouseButtonNames.ForBinding(_action, _bindingIndex);

        if (string.IsNullOrWhiteSpace(display))
            display = GameStrings.Get("controls.unassigned");

        // 他の行と同じキーになっていればセルを赤く示す（割当自体は通す）。
        InputRebindCatalog.Entry entry = new InputRebindCatalog.Entry(_actionId, _compositePart, _labelKey, null);
        string conflictLabelKey = InputRebindCatalog.FindConflictLabelKey(
            _asset, _controlScheme, entry, effectivePath);

        bool conflicting = !string.IsNullOrEmpty(conflictLabelKey);
        SetCell(display, conflicting ? KeyTextConflict : KeyText, conflicting ? CellConflict : CellNormal);
    }

    void SetCell(string text, Color textColor, Color cellColor)
    {
        _keyLabel.text = text;
        _keyLabel.color = textColor;
        if (_keyCellBackground != null)
            _keyCellBackground.color = cellColor;
    }

    void StartRebind()
    {
        if (_action == null || _bindingIndex < 0)
            return;

        // 同じセルをもう一度押されたときに素通しすると、走っている待ち受けを捨てずに
        // 上書きしてしまう。捨てられた側は生きたまま入力を拾い続けるし、
        // 二度目が控える「元の有効状態」が false になるので**アクションが二度と戻らない。**
        if (_activeRebindRow != null)
            _activeRebindRow.CancelRebind();

        _activeRebindRow = this;

        string waitKey = _controlScheme == "Gamepad" ? "controls.press_any_button" : "controls.press_any_key";
        SetCell(GameStrings.Get(waitKey), WaitingText, CellWaiting);

        // 割当中は該当アクションを止める。有効なままだと入力待ちが取れない。
        bool wasEnabled = _action.enabled;
        _pendingReEnable = wasEnabled;
        _action.Disable();

        // パッドの決定でセルを押した直後は、その決定ボタンがまだ離されていない。
        // そのまま入力待ちに入ると**自分の決定ボタンをそのまま割り当ててしまう。**
        // さらに待っているあいだスティックで選択が動くと、どのセルの話か分からなくなるので
        // EventSystem のナビもいったん止める。
        if (UiInputMode.IsSelectionMode)
        {
            SuspendUiNavigation();

            if (_rebindStartRoutine != null)
                StopCoroutine(_rebindStartRoutine);
            _rebindStartRoutine = StartCoroutine(CoStartRebindAfterRelease(wasEnabled));
            return;
        }

        BeginRebindOperation(wasEnabled);
    }

    /// <summary>
    /// 決定ボタンが離れてから入力待ちに入る。上限を置いて、押しっぱなしでも詰まらせない。
    ///
    /// <para>
    /// 見張るのは生の buttonSouth ではなく <b>Submit アクション</b>。
    /// このプロジェクトの UI マップは Submit = buttonEast（任天堂配置）なので、
    /// 生のボタン名で書くと**見張る相手を間違えて素通しする。**
    /// </para>
    /// </summary>
    IEnumerator CoStartRebindAfterRelease(bool wasEnabled)
    {
        const float MaxWaitSeconds = 1.0f;
        float waited = 0f;

        InputAction submit = ProjectInputActions.UiSubmit;

        while (waited < MaxWaitSeconds)
        {
            bool held = submit != null && submit.IsPressed();

            // Submit が取れない環境向けの保険。どのボタンでも押されている間は待つ。
            if (!held)
            {
                Gamepad pad = Gamepad.current;
                held = pad != null
                    && (pad.buttonSouth.isPressed || pad.buttonEast.isPressed
                        || pad.buttonNorth.isPressed || pad.buttonWest.isPressed);
            }

            if (!held)
                break;

            waited += Time.unscaledDeltaTime;
            yield return null;
        }

        // 離した直後の余韻。0 だと同じフレームの入力を拾うことがある。
        yield return new WaitForSecondsRealtime(0.08f);

        _rebindStartRoutine = null;

        if (_activeRebindRow != this)
        {
            // 途中で別の行に持っていかれた。止めたアクションと UI ナビをここで戻す。
            RestorePendingAction();
            ResumeUiNavigation();
            yield break;
        }

        BeginRebindOperation(wasEnabled);
    }

    void BeginRebindOperation(bool wasEnabled)
    {
        _rebindOp = _action.PerformInteractiveRebinding(_bindingIndex)
            // マウスの移動・ホイールや anyKey は「押された」と誤検出されるので除外する。
            .WithControlsExcluding("<Mouse>/position")
            .WithControlsExcluding("<Mouse>/delta")
            .WithControlsExcluding("<Mouse>/scroll")
            .WithControlsExcluding("<Keyboard>/anyKey")
            .OnMatchWaitForAnother(0.05f)
            .OnComplete(op => OnRebindFinished(wasEnabled))
            .OnCancel(op => OnRebindFinished(wasEnabled));

        if (_controlScheme == "Gamepad")
        {
            _rebindOp.WithControlsHavingToMatchPath("<Gamepad>");
            _rebindOp.WithCancelingThrough("<Gamepad>/start");
        }
        else
        {
            // キーマウはキーボードとマウスの両方を受け付けたいので、
            // MatchPath は指定せずゲームパッド側だけを除外する。
            _rebindOp.WithControlsExcluding("<Gamepad>");
            _rebindOp.WithCancelingThrough("<Keyboard>/escape");
        }

        _rebindOp.Start();
    }

    void OnRebindFinished(bool reEnable)
    {
        CleanupRebindOp();
        ResumeUiNavigation();

        _pendingReEnable = false;
        if (reEnable)
            _action.Enable();

        InputBindingPersistence.Save();

        if (_activeRebindRow == this)
            _activeRebindRow = null;

        BindingsChanged?.Invoke();
    }

    void CancelRebind()
    {
        // 待ち受けに入る前に取り消された場合、OnRebindFinished は一度も通らない。
        // ここで戻さないと、**止めたアクション（Interact / Jump など）が
        // セッションのあいだずっと死んだままになる。**
        if (_rebindStartRoutine != null)
        {
            StopCoroutine(_rebindStartRoutine);
            _rebindStartRoutine = null;

            RestorePendingAction();
            ResumeUiNavigation();
            RefreshDisplay();

            if (_activeRebindRow == this)
                _activeRebindRow = null;
            return;
        }

        _rebindOp?.Cancel();
    }

    void RestorePendingAction()
    {
        if (!_pendingReEnable)
            return;

        _pendingReEnable = false;
        _action?.Enable();
    }

    void CleanupRebindOp()
    {
        _rebindOp?.Dispose();
        _rebindOp = null;
    }

    void SuspendUiNavigation()
    {
        if (_suspendedUiNavigation)
            return;

        _suspendedUiNavigation = true;
        UiEventSystemUtility.SetUiNavigationEnabled(false);
    }

    void ResumeUiNavigation()
    {
        if (!_suspendedUiNavigation)
            return;

        _suspendedUiNavigation = false;

        // 止める前の状態をそのまま戻すのではなく、いまのデバイス設定から決め直す。
        // 割当中にキーマウへ持ち替えられている場合がある。
        UiInputMode.ApplyForCurrentContext();

        if (UiInputMode.IsSelectionMode && _keyCell != null)
            UiEventSystemUtility.FocusSelectable(_keyCell);
    }

#if UNITY_EDITOR
    public void EditorSetup(
        string actionId,
        string controlScheme,
        string compositePart,
        string labelKey,
        TMP_Text actionLabel,
        Button keyCell,
        Image keyCellBackground,
        TMP_Text keyLabel)
    {
        _actionId = actionId;
        _controlScheme = controlScheme;
        _compositePart = compositePart ?? string.Empty;
        _labelKey = labelKey;
        _actionLabel = actionLabel;
        _keyCell = keyCell;
        _keyCellBackground = keyCellBackground;
        _keyLabel = keyLabel;
    }
#endif
}
