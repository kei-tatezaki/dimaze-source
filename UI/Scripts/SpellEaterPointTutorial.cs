using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// スペルイーターのポイントの使い方のチュートリアル（2026-11-18）。
///
/// <para>
/// フィールドでは勝手に始まらない。バックパックを 0.35 秒開き続けた時に、ポイントが残っていて（ガイドがオンで、まだ見ていなければ）始まる。
/// 毎フレーム「本物の UI の今の状態」から段階を決めるので、途中で何を押しても案内が合う:
/// 1 「スペルイーター」のタブを開く → 2 光っている芽を選んで、もう一度押す → 3 伸びた！（4 秒）。
/// 入力は奪わず、時間も止めない（アニメは unscaled）。
/// </para>
/// <para>
/// バックパックの中の他のチュートリアルと重ならないよう、<see cref="BackpackTutorialGate"/> の札を取ってから出す（取れなければ次に開き直すまで待つ）。
/// 使わずに閉じたら「見た」にしない（次にバックパックを開いた時、ポイントが残っていればまた出る）。
/// 自分でポイントを使った人には出さない（<see cref="SpellEaterTree.Changed"/> でポイントの減りを見て「見た」にする）。
/// </para>
/// </summary>
public sealed class SpellEaterPointTutorial : MonoBehaviour
{
    public const string GuideBeatId = "eater_points";

    const float OpenDelay = 0.35f;        // バックパックを開いてから始めるまで（先に札を取るチュートリアルに譲る）
    const float DoneSeconds = 4f;         // 「伸びた！」を出す長さ
    const float FramePad = 8f;            // 目印の枠と対象の間
    const float FrameThick = 4f;
    const float ScreenMargin = 24f;
    const float MaxWidth = 560f;
    const float PanelPadX = 20f;
    const float PanelGap = 14f;           // 対象と吹き出しの間
    static readonly Color Purple = new Color(0.85f, 0.55f, 1f);

    static SpellEaterPointTutorial s_instance;
    static bool s_subscribed;
    static int s_lastPoints = -1;

    /// <summary>通しチェック用: true の間は出さない。</summary>
    public static bool Suppressed;
    /// <summary>通しチェック用: true ならガイドの設定も「見た」の記録も無視して出す。</summary>
    public static bool DebugForce;
    public static bool IsRunning => s_instance != null && s_instance._running;
    /// <summary>0 = 出ていない、1〜3 = 今の段階。</summary>
    public static int DebugStep => IsRunning ? s_instance._step : 0;
    /// <summary>今、枠で囲んでいる物の名前（無ければ ""）。</summary>
    public static string DebugTargetName => IsRunning && s_instance._target != null ? s_instance._target.name : "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_instance = null;
        s_subscribed = false;
        s_lastPoints = -1;
        Suppressed = false;
        DebugForce = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        if (!s_subscribed)
        {
            SpellEaterTree.Changed += OnTreeChanged;
            SceneManager.sceneLoaded += OnSceneLoaded;
            s_subscribed = true;
        }
        s_lastPoints = SpellEaterTree.Points;
        var go = new GameObject("[SpellEaterPointTutorial]");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellEaterPointTutorial>();
    }

    /// <summary>自分でポイントを使った人には出さない。</summary>
    static void OnTreeChanged()
    {
        int p = SpellEaterTree.Points;
        // スロットの読み込み（Import / ResetToEmpty）でポイントがまとめて変わるのは「使った」ではない。覚えている数だけ合わせて、出ていれば止める
        if (SpellEaterTree.IsReloading)
        {
            s_lastPoints = p;
            if (s_instance != null && s_instance._running) s_instance.Stop();
            return;
        }
        if (s_lastPoints >= 0 && p < s_lastPoints && !GameplayGuideDirector.HasSeenBeat(GuideBeatId))
            GameplayGuideDirector.MarkBeatSeen(GuideBeatId);
        s_lastPoints = p;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (s_instance != null && s_instance._running) s_instance.Stop();
        BackpackTutorialGate.ForceClear();
    }

    // ---------------------------------------------------------------- 状態
    bool _running, _blocked, _finishing, _doneThisOpen;
    int _step, _startPoints;
    float _openFor, _finishAt;
    RectTransform _target;

    // ---------------------------------------------------------------- 表示
    Canvas _canvas;
    RectTransform _canvasRt, _frameRoot, _panel;
    readonly Image[] _bars = new Image[4];   // 上・下・左・右
    TextMeshProUGUI _head, _body;
    string _shownMsg;
    Vector2 _panelSize;
    readonly Vector3[] _corners = new Vector3[4];

    static bool Eligible()
    {
        if (SpellEaterTree.Points <= 0) return false;
        if (Suppressed || MinimalSkillSwapPrompt.IsGuideOpen) return false;
        if (GameplayGuideDirector.IsDebugSuppressed) return false;   // 自動テスト用（エディタ／開発ビルドのみ）
        if (DebugForce) return true;
        return GameSettings.GameplayGuideEnabled && !GameplayGuideDirector.HasSeenBeat(GuideBeatId);
    }

    void LateUpdate()
    {
        bool open = ItemBoxUI.IsInventoryOpen;
        if (!open)
        {
            _openFor = 0f; _blocked = false; _doneThisOpen = false;
            if (_running) Stop();
            return;
        }
        if (!_running)
        {
            _openFor += Time.unscaledDeltaTime;
            if (_blocked || _doneThisOpen || _openFor < OpenDelay || !Eligible()) return;
            if (!BackpackTutorialGate.TryClaim(GuideBeatId)) { _blocked = true; return; }   // 他のチュートリアルが出ている。開き直すまで待つ
            Begin();
        }
        Tick();
    }

    void OnDestroy()
    {
        if (_running) BackpackTutorialGate.Release(GuideBeatId);
        if (s_instance == this) s_instance = null;
    }

    void Begin()
    {
        _running = true; _finishing = false; _step = 0; _target = null; _shownMsg = null;
        _startPoints = SpellEaterTree.Points;
        EnsureUi();
        _canvas.gameObject.SetActive(true);
    }

    void Stop()
    {
        _running = false; _step = 0; _target = null; _finishing = false;
        if (_canvas != null) _canvas.gameObject.SetActive(false);
        BackpackTutorialGate.Release(GuideBeatId);
    }

    void Tick()
    {
        if (Suppressed) { Stop(); return; }

        // ポイントが減った = 使った。「見た」にして、締めの一言を 4 秒出す
        if (!_finishing && SpellEaterTree.Points < _startPoints)
        {
            _finishing = true;
            _finishAt = Time.unscaledTime + DoneSeconds;
            GameplayGuideDirector.MarkBeatSeen(GuideBeatId);
        }

        string msg;
        if (_finishing)
        {
            if (Time.unscaledTime >= _finishAt) { _doneThisOpen = true; Stop(); return; }
            _step = 3; _target = null;
            msg = GameStrings.T("枝が伸びた！ レベルが上がるたびにポイントが入る。バックパックの赤い数字が合図",
                "The branch grew! You get a point every level. Watch for the red number on the Backpack",
                "O ramo cresceu! Você ganha um ponto a cada nível. Fique de olho no número vermelho na Mochila");
        }
        else if (!ItemBoxUI.IsEaterTabShowing)
        {
            _step = 1; _target = ItemBoxUI.EaterTabButtonRectForTutorial;
            string key = ActionGlyph.IsPad ? "RB" : "E";
            msg = GameStrings.T("スペルイーターが育った！ ポイントで枝を伸ばせる。『スペルイーター』タブを開こう",
                "Your Spell Eater grew! Spend the point to grow a branch. Open the Spell Eater tab",
                "O seu Spell Eater cresceu! Gaste o ponto para crescer um ramo. Abra a aba Spell Eater") + " (" + key + ")";
        }
        else
        {
            _step = 2;
            _target = SpellCodexPanel.TreeRecommendedNodeRectForTutorial;
            if (_target == null) _target = SpellCodexPanel.TreeAreaRectForTutorial;
            msg = GameStrings.T("光っている芽を選んで、もう一度押すと枝が伸びる（ポイントを 1 使う）",
                "Select the glowing bud, then press again to grow it (uses 1 point)",
                "Selecione o botão brilhante e pressione de novo para crescer (usa 1 ponto)");
        }
        Present(msg);
    }

    // ---------------------------------------------------------------- 描く
    void EnsureUi()
    {
        if (_canvas != null) return;
        _canvas = SpellEaterUiKit.OverlayCanvas("[SpellEaterPointTutorialCanvas]", 1000);
        _canvasRt = (RectTransform)_canvas.transform;

        _frameRoot = SpellEaterUiKit.Rect("Frame", _canvasRt);
        SpellEaterUiKit.Stretch(_frameRoot);
        for (int i = 0; i < 4; i++)
        {
            var bar = SpellEaterUiKit.Img("Bar" + i, _frameRoot, Purple);
            bar.rectTransform.anchorMin = bar.rectTransform.anchorMax = bar.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _bars[i] = bar;
        }

        var panelImg = SpellEaterUiKit.Img("Callout", _canvasRt, new Color(0.05f, 0.04f, 0.03f, 0.92f));
        _panel = panelImg.rectTransform;
        _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0.5f, 0.5f);
        SpellEaterUiKit.Border(_panel, UiTheme.Brass, 2f);
        _head = SpellEaterUiKit.Text("Head", _panel, "", 20f, Purple, TextAlignmentOptions.TopLeft);
        _head.fontStyle = FontStyles.Bold;
        _body = SpellEaterUiKit.Text("Body", _panel, "", 28f, Color.white, TextAlignmentOptions.TopLeft);
        _body.enableWordWrapping = true;
        foreach (var t in new[] { _head, _body })
        {
            var rt = t.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        }
    }

    void Present(string msg)
    {
        if (_canvas == null || _canvasRt == null) return;
        // 重なり順: バックパックの Canvas より +50、カーソル（32767）より下
        Canvas bc = ItemBoxUI.BackpackCanvasForTutorial;
        int order = Mathf.Min(bc != null ? bc.sortingOrder + 50 : 1000, 32700);
        if (_canvas.sortingOrder != order) _canvas.sortingOrder = order;

        Rect cr = _canvasRt.rect;
        if (cr.width < 10f || cr.height < 10f) { _frameRoot.gameObject.SetActive(false); _panel.gameObject.SetActive(false); return; }

        // 文が変わった時だけ測り直す
        if (msg != _shownMsg)
        {
            _shownMsg = msg;
            _head.text = GameStrings.T("チュートリアル", "TUTORIAL", "TUTORIAL");
            _body.text = msg;
            Vector2 hv = _head.GetPreferredValues(_head.text);
            Vector2 bv = _body.GetPreferredValues(msg, MaxWidth - PanelPadX * 2f, 0f);
            float hw = Mathf.Ceil(hv.x) + 4f, hh = Mathf.Ceil(hv.y);
            float bw = Mathf.Min(Mathf.Ceil(bv.x) + 4f, MaxWidth - PanelPadX * 2f), bh = Mathf.Ceil(bv.y);
            _head.rectTransform.sizeDelta = new Vector2(hw, hh);
            _head.rectTransform.anchoredPosition = new Vector2(PanelPadX, -14f);
            _body.rectTransform.sizeDelta = new Vector2(bw, bh);
            _body.rectTransform.anchoredPosition = new Vector2(PanelPadX, -14f - hh - 6f);
            _panelSize = new Vector2(Mathf.Max(hw, bw) + PanelPadX * 2f, 14f + hh + 6f + bh + 16f);
            _panel.sizeDelta = _panelSize;
        }

        bool hasTarget = TryGetTargetRect(_target, out Rect tr);
        Rect e = new Rect(tr.xMin - FramePad, tr.yMin - FramePad, tr.width + FramePad * 2f, tr.height + FramePad * 2f);
        _frameRoot.gameObject.SetActive(hasTarget);
        _panel.gameObject.SetActive(hasTarget || _step == 3);
        if (_step != 3 && !hasTarget) return;   // 対象がまだ出ていない一瞬は何も出さない

        if (hasTarget)
        {
            float a = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f * 1.3f));
            Color c = Purple; c.a = a;
            for (int i = 0; i < 4; i++) _bars[i].color = c;
            SetBar(_bars[0], new Vector2(e.center.x, e.yMax - FrameThick * 0.5f), new Vector2(e.width, FrameThick));
            SetBar(_bars[1], new Vector2(e.center.x, e.yMin + FrameThick * 0.5f), new Vector2(e.width, FrameThick));
            SetBar(_bars[2], new Vector2(e.xMin + FrameThick * 0.5f, e.center.y), new Vector2(FrameThick, Mathf.Max(0f, e.height - FrameThick * 2f)));
            SetBar(_bars[3], new Vector2(e.xMax - FrameThick * 0.5f, e.center.y), new Vector2(FrameThick, Mathf.Max(0f, e.height - FrameThick * 2f)));
        }
        _panel.anchoredPosition = PlacePanel(hasTarget, e, _panelSize, cr.width, cr.height);
    }

    static void SetBar(Image bar, Vector2 pos, Vector2 size)
    {
        bar.rectTransform.anchoredPosition = pos;
        bar.rectTransform.sizeDelta = size;
    }

    /// <summary>吹き出しの置き場所: 対象の下 → 上 → 右 → 左。画面の中に収め、対象（枠）には重ねない。</summary>
    static Vector2 PlacePanel(bool hasTarget, Rect e, Vector2 size, float w, float h)
    {
        float minX = -w * 0.5f + ScreenMargin + size.x * 0.5f, maxX = w * 0.5f - ScreenMargin - size.x * 0.5f;
        float minY = -h * 0.5f + ScreenMargin + size.y * 0.5f, maxY = h * 0.5f - ScreenMargin - size.y * 0.5f;
        if (maxX < minX) maxX = minX;
        if (maxY < minY) maxY = minY;
        if (!hasTarget) return new Vector2(0f, minY + 40f);   // 対象なし: 画面のいちばん下の真ん中（ツリーや数字に重ねない）

        Vector2[] cands =
        {
            new Vector2(e.center.x, e.yMin - PanelGap - size.y * 0.5f),   // 下
            new Vector2(e.center.x, e.yMax + PanelGap + size.y * 0.5f),   // 上
            new Vector2(e.xMax + PanelGap + size.x * 0.5f, e.center.y),   // 右
            new Vector2(e.xMin - PanelGap - size.x * 0.5f, e.center.y),   // 左
        };
        for (int i = 0; i < cands.Length; i++)
        {
            Vector2 p = new Vector2(Mathf.Clamp(cands[i].x, minX, maxX), Mathf.Clamp(cands[i].y, minY, maxY));
            if (!new Rect(p - size * 0.5f, size).Overlaps(e)) return p;
        }
        // どこにも収まらない（対象が画面ほど大きい）ときは、対象の上の端の内側に置く
        return new Vector2(Mathf.Clamp(e.center.x, minX, maxX), Mathf.Clamp(e.yMax - PanelGap - size.y * 0.5f, minY, maxY));
    }

    /// <summary>対象の矩形をこの Canvas の座標（中心が原点）に直す。他の Canvas（オーバーレイ・カメラ）の物にも対応。</summary>
    bool TryGetTargetRect(RectTransform t, out Rect r)
    {
        r = default;
        if (t == null || !t.gameObject.activeInHierarchy) return false;
        t.GetWorldCorners(_corners);
        Camera cam = null;
        Canvas cv = t.GetComponentInParent<Canvas>();
        if (cv != null)
        {
            cv = cv.rootCanvas;
            if (cv.renderMode != RenderMode.ScreenSpaceOverlay) cam = cv.worldCamera;
        }
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            Vector2 sp = RectTransformUtility.WorldToScreenPoint(cam, _corners[i]);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRt, sp, null, out Vector2 lp)) return false;
            if (lp.x < minX) minX = lp.x;
            if (lp.x > maxX) maxX = lp.x;
            if (lp.y < minY) minY = lp.y;
            if (lp.y > maxY) maxY = lp.y;
        }
        r = Rect.MinMaxRect(minX, minY, maxX, maxY);
        return true;
    }
}
