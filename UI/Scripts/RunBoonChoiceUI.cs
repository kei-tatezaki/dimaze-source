using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 層を上がるたびに出る「ラン中だけの恵み」の 3 択（2026-11-18）。プレハブ不要で、実行時に Canvas とカードを作る。
/// 操作: キー 1/2/3・左右＋決定（Enter/Space）・マウスのクリック・パッドの十字／左スティック＋A。
/// 出ている間は UiPanelStack の SkillSwap 層に載って操作を止める（時間は止めない）。
/// 層タイトルカード・演出・他の画面が終わるまで待ってから出す。切る: <c>RunBoons.Enabled = false</c>
/// </summary>
public sealed class RunBoonChoiceUI : MonoBehaviour
{
    const int CardCount = 3;
    const float StartDelay = 0.8f;      // 層に着いてから最低これだけ待つ
    const float CalmSeconds = 0.4f;     // 他の演出・画面が無い状態がこの間続いてから出す
    const float InputGrace = 0.35f;     // 出た直後の誤操作よけ

    static RunBoonChoiceUI s_instance;

    int _pending;
    float _waited, _calm;
    bool _open;
    float _openAge;
    int _sel;
    float _padStickPrev;
    Canvas _canvas;
    readonly RunBoonId[] _choices = new RunBoonId[CardCount];
    int _choiceCount;
    bool _bossHint;   // 次の層がボス層（氷の舌を固定した）
    readonly RectTransform[] _cards = new RectTransform[CardCount];
    readonly Image[] _cardBg = new Image[CardCount];

    /// <summary>3 択を出す（今の画面が落ち着いてから）。Enabled が false なら何もしない。</summary>
    public static void Offer()
    {
        if (!RunBoons.Enabled) return;
        if (s_instance == null)
        {
            var go = new GameObject("__RunBoonChoiceUI");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<RunBoonChoiceUI>();
        }
        s_instance._pending++;
        s_instance._waited = 0f;
        s_instance._calm = 0f;
    }

    // 層に入った時に出す（いつも拠点を通るので、層の番号が変わったのを合図にする）
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        RunBoons.LastOfferedDepth = 0;
        RunGoal.Changed -= OnDepthChanged;
        RunGoal.Changed += OnDepthChanged;
    }

    static void OnDepthChanged()
    {
        int depth = RunGoal.Depth;
        if (depth < 0)
        {
            // ダンジョンを出た。出しかけは捨てる
            if (s_instance != null) s_instance._pending = 0;
            return;
        }
        if (depth < 1 || depth <= RunBoons.LastOfferedDepth) return;   // 2 層目以降、同じ層では 1 回だけ
        RunBoons.LastOfferedDepth = depth;
        Offer();
    }

    static bool IsBusy() =>
        FloorTitleCard.IsShowing   // IsIntroPending は「渦に触れる」まで続くので見ない
        || PlayerInputModeState.IsCinematicBlockActive
        || PlayerInputModeState.IsEntryLoadingBlockActive
        || !UiPanelStack.IsEmpty;

    void Update()
    {
        if (_open) { TickOpen(); return; }
        if (_pending <= 0) return;
        if (!RunBoons.Enabled) { _pending = 0; return; }

        _waited += Time.unscaledDeltaTime;
        _calm = IsBusy() ? 0f : _calm + Time.unscaledDeltaTime;
        if (_waited < StartDelay || _calm < CalmSeconds) return;

        _pending--;
        TryOpen();
    }

    void TryOpen()
    {
        // 首の枝が 0 段だと届く距離が 0 のままで「長い首」が効かないので候補から外す
        List<RunBoonId> exclude = null;
        if (SpellEaterTree.ReachScaleByLevel[SpellEaterTree.EffectiveLevel(SpellEaterTree.Branch.Reach)] <= 0f)
            exclude = new List<RunBoonId> { RunBoonId.LongNeck };
        // 次の層がボス層なら氷の舌を 1 枚目に固定（上限・除外なら RollChoices 側で固定されない）
        bool beforeBoss = DungeonGen.DungeonBossFloorRule.IsBossDepth(RunGoal.Depth + 1);
        RunBoonId? forced = beforeBoss ? RunBoonId.IceTongue : (RunBoonId?)null;
        RunBoonId[] rolled = RunBoons.RollChoices(new System.Random(), 3, exclude, forced);
        if (rolled.Length == 0) return;   // 全部上限なら出さない
        _bossHint = beforeBoss && rolled[0] == RunBoonId.IceTongue;
        if (!UiPanelStack.TryPush(UiPanelStack.Layer.SkillSwap)) { _pending++; _calm = 0f; return; }

        _choiceCount = Mathf.Min(CardCount, rolled.Length);
        for (int i = 0; i < _choiceCount; i++) _choices[i] = rolled[i];
        Build();
        _sel = 0;
        _open = true;
        _openAge = 0f;
        _padStickPrev = 0f;
        Refresh();
        UiCursorPolicy.ApplyForCurrentMode();
    }

    void Build()
    {
        if (_canvas != null) Destroy(_canvas.gameObject);
        _canvas = SpellEaterUiKit.OverlayCanvas("RunBoonChoiceCanvas", 960);
        _canvas.transform.SetParent(transform, false);

        Image dim = SpellEaterUiKit.Img("Dim", _canvas.transform, new Color(0f, 0f, 0f, 0.6f));
        SpellEaterUiKit.Stretch(dim.rectTransform);

        TextMeshProUGUI title = SpellEaterUiKit.Text("Title", _canvas.transform,
            GameStrings.T("恵みを 1 つ選ぶ", "Choose a Boon", "Escolha uma Bênção"), 44f, UiTheme.BrassLight);
        SetCenter(title.rectTransform, new Vector2(0f, 230f), new Vector2(900f, 70f));
        TextMeshProUGUI sub = SpellEaterUiKit.Text("Sub", _canvas.transform,
            GameStrings.T("このランの間だけ効く", "Lasts only for this run", "Dura só nesta expedição"), 22f, UiTheme.TextMuted);
        SetCenter(sub.rectTransform, new Vector2(0f, 180f), new Vector2(900f, 40f));

        const float w = 440f, h = 300f, gap = 36f;
        float total = _choiceCount * w + (_choiceCount - 1) * gap;
        for (int i = 0; i < _choiceCount; i++)
        {
            float x = -total * 0.5f + w * 0.5f + i * (w + gap);
            Image bg = SpellEaterUiKit.Img("Card" + i, _canvas.transform, UiTheme.HudPanel);
            SetCenter(bg.rectTransform, new Vector2(x, -10f), new Vector2(w, h));
            SpellEaterUiKit.Border(bg.rectTransform, UiTheme.Brass, 2f);
            _cards[i] = bg.rectTransform;
            _cardBg[i] = bg;

            RunBoonId id = _choices[i];
            TextMeshProUGUI num = SpellEaterUiKit.Text("Num", bg.rectTransform, (i + 1).ToString(), 40f, UiTheme.Brass, TextAlignmentOptions.TopLeft);
            num.rectTransform.anchorMin = new Vector2(0f, 1f); num.rectTransform.anchorMax = new Vector2(0f, 1f); num.rectTransform.pivot = new Vector2(0f, 1f);
            num.rectTransform.anchoredPosition = new Vector2(18f, -12f); num.rectTransform.sizeDelta = new Vector2(70f, 56f);

            TextMeshProUGUI name = SpellEaterUiKit.Text("Name", bg.rectTransform, RunBoons.NameOf(id), 36f, UiTheme.TextStrong);
            name.rectTransform.anchorMin = new Vector2(0f, 1f); name.rectTransform.anchorMax = new Vector2(1f, 1f); name.rectTransform.pivot = new Vector2(0.5f, 1f);
            name.rectTransform.anchoredPosition = new Vector2(0f, -70f); name.rectTransform.sizeDelta = new Vector2(-40f, 52f);
            name.enableAutoSizing = true; name.fontSizeMin = 20f; name.fontSizeMax = 36f;

            TextMeshProUGUI desc = SpellEaterUiKit.Text("Desc", bg.rectTransform, RunBoons.DescOf(id), 24f, UiTheme.TextStrong);
            desc.enableWordWrapping = true;
            desc.rectTransform.anchorMin = new Vector2(0f, 0f); desc.rectTransform.anchorMax = new Vector2(1f, 1f);
            desc.rectTransform.offsetMin = new Vector2(28f, 60f); desc.rectTransform.offsetMax = new Vector2(-28f, -135f);

            int have = RunBoons.Stacks(id);
            TextMeshProUGUI st = SpellEaterUiKit.Text("Stack", bg.rectTransform,
                GameStrings.T("重ね ", "Stack ", "Nível ") + have + " → " + (have + 1) + " / " + RunBoons.MaxStacks, 20f, UiTheme.TextMuted);
            st.rectTransform.anchorMin = new Vector2(0f, 0f); st.rectTransform.anchorMax = new Vector2(1f, 0f); st.rectTransform.pivot = new Vector2(0.5f, 0f);
            st.rectTransform.anchoredPosition = new Vector2(0f, 14f); st.rectTransform.sizeDelta = new Vector2(-30f, 34f);
        }

        TextMeshProUGUI hint = SpellEaterUiKit.Text("Hint", _canvas.transform,
            GameStrings.T("1 / 2 / 3　または　クリック　（← → で選んで決定）", "1 / 2 / 3 or click  (← → to select, then confirm)", "1 / 2 / 3 ou clique  (← → para escolher e confirmar)"), 22f, UiTheme.TextMuted);
        SetCenter(hint.rectTransform, new Vector2(0f, -230f), new Vector2(1100f, 40f));

        // カード（中心 -10・高さ 300 → 下端 -160）とヒント（-230）の間に一言
        if (_bossHint)
        {
            TextMeshProUGUI warn = SpellEaterUiKit.Text("BossHint", _canvas.transform,
                GameStrings.T("この先に主がいる。弱点は氷", "A boss waits ahead. It is weak to ice.", "Um chefe aguarda adiante. Fraco contra gelo."), 22f, UiTheme.BrassLight);
            SetCenter(warn.rectTransform, new Vector2(0f, -190f), new Vector2(1100f, 36f));
        }
    }

    static void SetCenter(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos; rt.sizeDelta = size;
    }

    void Refresh()
    {
        for (int i = 0; i < _choiceCount; i++)
        {
            bool on = i == _sel;
            _cardBg[i].color = on ? UiTheme.SurfaceLight : UiTheme.HudPanel;
            _cards[i].localScale = Vector3.one * (on ? 1.05f : 1f);
        }
    }

    void TickOpen()
    {
        _openAge += Time.unscaledDeltaTime;

        // 他の処理で層が畳まれたら（シーン切替・強制クリアなど）何も選ばずに閉じる
        if (!UiPanelStack.IsLayerOpen(UiPanelStack.Layer.SkillSwap)) { Close(false); return; }

        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;
        Gamepad pad = Gamepad.current;

        // マウスが乗ったカードを選択中にする
        int hover = -1;
        if (mouse != null)
        {
            Vector2 mp = mouse.position.ReadValue();
            for (int i = 0; i < _choiceCount; i++)
                if (RectTransformUtility.RectangleContainsScreenPoint(_cards[i], mp, null)) { hover = i; break; }
            if (hover >= 0 && mouse.delta.ReadValue().sqrMagnitude > 0.01f && hover != _sel) { _sel = hover; Refresh(); }
        }

        if (_openAge < InputGrace) return;

        int pick = -1;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) pick = 0;
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) pick = 1;
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) pick = 2;
            if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) Move(-1);
            if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) Move(1);
            if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) pick = _sel;
        }
        if (pad != null)
        {
            float sx = pad.leftStick.ReadValue().x;
            if (pad.dpad.left.wasPressedThisFrame || (sx < -0.6f && _padStickPrev >= -0.6f)) Move(-1);
            if (pad.dpad.right.wasPressedThisFrame || (sx > 0.6f && _padStickPrev <= 0.6f)) Move(1);
            _padStickPrev = sx;
            if (pad.buttonSouth.wasPressedThisFrame) pick = _sel;
        }
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && hover >= 0) pick = hover;

        if (pick >= 0 && pick < _choiceCount)
        {
            RunBoons.Grant(_choices[pick]);
            Close(true);
        }
    }

    void Move(int d)
    {
        _sel = (_sel + d + _choiceCount) % _choiceCount;
        Refresh();
    }

    void Close(bool picked)
    {
        _open = false;
        if (_canvas != null) { Destroy(_canvas.gameObject); _canvas = null; }
        if (UiPanelStack.IsLayerOpen(UiPanelStack.Layer.SkillSwap))
            UiPanelStack.Pop(UiPanelStack.Layer.SkillSwap);
        UiCursorPolicy.ApplyForCurrentMode();
        _waited = 0f; _calm = 0f;
    }

    void OnDestroy()
    {
        if (_open && UiPanelStack.IsLayerOpen(UiPanelStack.Layer.SkillSwap))
            UiPanelStack.Pop(UiPanelStack.Layer.SkillSwap);
        if (s_instance == this) s_instance = null;
    }
}
