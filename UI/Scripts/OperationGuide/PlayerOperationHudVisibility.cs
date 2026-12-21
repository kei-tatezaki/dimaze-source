using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 画面隅の操作一覧（<c>PlayerOperationPanel</c>）を「しばらく動かなかったとき」だけ出す。
///
/// <b>なぜ時間で出すのか。</b>
/// 操作が分からない人は、分からない所で<b>手が止まる</b>。止まった瞬間こそ一覧が要る瞬間で、
/// 動けている間は要らない ―― 常に出すと慣れた人の画面を汚し、
/// 「ガイドを読み終えるまで」で切ると、読んだが覚えていない人を置き去りにする。
/// 手が止まったら出し、触ったら引っ込める。展示で来場者が固まる事故への答えにもなる。
///
/// <b>「動いた」の定義。</b>
/// キー・マウスのボタン・パッドのボタン・左スティック、または自キャラが実際に移動したら「動いた」。
/// マウス移動と右スティック（視点だけ）は数えない ―― 迷っている人は、
/// 立ち止まって辺りを見回していることが多い。それを「動いている」と数えると一番要る人に出ない。
///
/// 配置不要。<see cref="Install"/> が起動時に自分で常駐オブジェクトを作る
/// （<see cref="GameplayGuideEncounterWatcher"/> と同じ流儀）。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerOperationHudVisibility : MonoBehaviour
{
    /// <summary>何秒止まっていたら出すか。短すぎると考えている最中にも出てうるさい。</summary>
    public static float IdleSecondsToShow { get; set; } = 6f;

    /// <summary>出すときの濃さ。読めるが、視線を奪わない程度。</summary>
    const float VisibleAlpha = 0.85f;

    /// <summary>出るときのフェード秒。止まった人に気づかせたいので、ゆっくりすぎない。</summary>
    const float FadeInSeconds = 0.35f;

    /// <summary>消えるときのフェード秒。パッと消えると壊れたように見える。</summary>
    const float FadeOutSeconds = 0.6f;

    /// <summary>この距離（m）以上キャラが動いたら「動いた」。ノックバックや坂の滑りも含めてよい。</summary>
    const float MoveThresholdMeters = 0.15f;

    /// <summary>スティック・トリガーの遊び。握っているだけの揺れで出たり消えたりしないように。</summary>
    const float StickDeadZone = 0.25f;

    /// <summary>表示可否の判定間隔。入力の検出だけは毎フレーム行う（短いタップを取りこぼさないため）。</summary>
    const float PollInterval = 0.2f;

    static PlayerOperationHudVisibility instance;

    GameObject panel;
    CanvasGroup group;
    float nextPollTime;
    float targetAlpha;
    float lastActivityTime;
    Transform player;
    Vector3 lastPlayerPosition;
    bool hasPlayerPosition;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (instance != null)
            return;

        var go = new GameObject(nameof(PlayerOperationHudVisibility));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PlayerOperationHudVisibility>();
    }

    /// <summary>今すぐ「動いた」扱いにする（シーン遷移直後などに一覧が居残らないように）。</summary>
    public static void NotifyActivity()
    {
        if (instance != null)
            instance.lastActivityTime = Time.unscaledTime;
    }

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        lastActivityTime = Time.unscaledTime;
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    void Update()
    {
        // timeScale = 0 でも止まらないよう unscaled で回す。
        float now = Time.unscaledTime;

        if (HasInputActivityThisFrame())
            lastActivityTime = now;

        if (now >= nextPollTime)
        {
            nextPollTime = now + PollInterval;

            if (HasPlayerMoved())
                lastActivityTime = now;

            targetAlpha = ShouldShow(now) ? VisibleAlpha : 0f;
        }

        Apply(Time.unscaledDeltaTime);
    }

    bool ShouldShow(float now)
    {
        // メニューを開いている間は出さない。メニュー右にも同じ一覧があり、二重になる。
        if (SystemMenuOverlay.IsMenuOpen)
            return false;

        // ガイドのカードを読ませている間は画面を空ける（GameplayGuidePresentation と同じ判断）。
        if (GameplayGuidePresentation.IsLocked)
            return false;

        // 演出中・インベントリ・メニュー等、自由に動けない間は「止まっている」の意味が違う。
        // その間は時計も止めておく（演出が明けた瞬間に出ると、止まっていたのは本人ではない）。
        if (!UiCursorPolicy.IsMoveMode || ItemBoxUI.IsInventoryOpen)
        {
            lastActivityTime = now;
            return false;
        }

        if (!ResolvePanel())
            return false;

        return now - lastActivityTime >= IdleSecondsToShow;
    }

    // ── 「動いた」の検出 ──────────────────────────────

    static bool HasInputActivityThisFrame()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.anyKey.isPressed)
            return true;

        Mouse mouse = Mouse.current;
        if (mouse != null
            && (mouse.leftButton.isPressed
                || mouse.rightButton.isPressed
                || mouse.middleButton.isPressed
                || mouse.scroll.ReadValue().sqrMagnitude > 0.01f))
        {
            return true;
        }

        Gamepad pad = Gamepad.current;
        if (pad != null && IsGamepadActive(pad))
            return true;

        return false;
    }

    /// <summary>右スティック（視点）以外の、パッドの何かが触られているか。</summary>
    static bool IsGamepadActive(Gamepad pad)
    {
        if (pad.leftStick.ReadValue().sqrMagnitude > StickDeadZone * StickDeadZone)
            return true;

        if (pad.leftTrigger.ReadValue() > StickDeadZone || pad.rightTrigger.ReadValue() > StickDeadZone)
            return true;

        return pad.buttonSouth.isPressed
            || pad.buttonEast.isPressed
            || pad.buttonWest.isPressed
            || pad.buttonNorth.isPressed
            || pad.leftShoulder.isPressed
            || pad.rightShoulder.isPressed
            || pad.leftStickButton.isPressed
            || pad.rightStickButton.isPressed
            || pad.startButton.isPressed
            || pad.selectButton.isPressed
            || pad.dpad.up.isPressed
            || pad.dpad.down.isPressed
            || pad.dpad.left.isPressed
            || pad.dpad.right.isPressed;
    }

    /// <summary>
    /// 自キャラが前回の判定から動いたか。入力が別経路（自動移動・乗り物など）でも拾える。
    /// Player は DontDestroyOnLoad だが作り直されることがあるので、消えたら探し直す。
    /// </summary>
    bool HasPlayerMoved()
    {
        if (player == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            player = go != null ? go.transform : null;
            hasPlayerPosition = false;
            if (player == null)
                return false;
        }

        Vector3 position = player.position;
        if (!hasPlayerPosition)
        {
            lastPlayerPosition = position;
            hasPlayerPosition = true;
            return false;
        }

        bool moved = (position - lastPlayerPosition).sqrMagnitude >= MoveThresholdMeters * MoveThresholdMeters;
        lastPlayerPosition = position;
        return moved;
    }

    // ── 表示 ──────────────────────────────────────

    bool ResolvePanel()
    {
        if (panel != null && group != null)
            return true;

        GameObject canvas = MainCanvasUtility.Find(true);
        if (canvas == null)
            return false;

        Transform found = MainCanvasUtility.FindChild(canvas.transform, "PlayerOperationPanel");
        if (found == null)
            return false;

        panel = found.gameObject;
        group = panel.GetComponent<CanvasGroup>();
        if (group == null)
            group = panel.AddComponent<CanvasGroup>();

        // 参照専用。クリックを吸わせるとホットバーやワールドのクリックを邪魔する。
        group.interactable = false;
        group.blocksRaycasts = false;
        return true;
    }

    void Apply(float delta)
    {
        if (panel == null || group == null)
            return;

        float seconds = targetAlpha > group.alpha ? FadeInSeconds : FadeOutSeconds;
        float step = seconds > 0f ? delta / seconds : 1f;
        group.alpha = Mathf.MoveTowards(group.alpha, targetAlpha, step);

        // 透明のまま置いておくと、レイアウトと Graphic の再構築だけが回り続ける。
        bool active = group.alpha > 0.001f;
        if (panel.activeSelf != active)
            panel.SetActive(active);
    }
}
