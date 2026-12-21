using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ボスを倒した時の結果カード（2026-11-18）。画面上寄りに帯を出して、時間・倒した敵・食べた魔法を見せる。
/// 時間は止めず、操作も奪わない（raycastTarget false）。塔の頂（10 層）だけ見出しと表示時間が変わる。
/// プレハブ不要で実行時に Canvas を作る。
/// </summary>
public sealed class BossClearCard : MonoBehaviour
{
    /// <summary>安全弁。false なら出さない。</summary>
    public static bool Enabled = true;

    public const int TowerTopFloor = 10;
    const int SortOrder = 45;
    const float DelaySeconds = 2.5f;
    const float ShowSeconds = 6f;
    const float TopShowSeconds = 9f;
    const float FadeInSeconds = 0.25f;
    const float FadeOutSeconds = 0.6f;
    const float BandWidth = 1100f, BandHeight = 210f, TopMargin = 150f;
    const float BoonLineExtra = 68f;   // 塔の頂で恵みの行（最大 2 行）を足す分の帯の高さ

    enum Phase { Idle, Waiting, Showing }

    static BossClearCard s_instance;

    Canvas _canvas;
    CanvasGroup _group;
    TextMeshProUGUI _title, _sub, _timeText, _killText, _eatText, _boonText;
    RectTransform _band;
    Phase _phase = Phase.Idle;
    int _floor;
    float _timer;
    float _showLength;
    bool _forceNow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("__BossClearCard");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<BossClearCard>();
    }

    /// <summary>ボス撃破の合図。depth は <see cref="RunGoal.Depth"/>（0 始まり）。</summary>
    public static void Notify(int depth)
    {
        if (!Enabled || depth < 0) return;
        if (s_instance == null) Boot();
        if (s_instance != null) s_instance.Begin(depth + 1, false);
    }

    /// <summary>テスト用。条件待ちをせず即表示。floorNumber は 1 始まり。</summary>
    public static void DebugShow(int floorNumber)
    {
        if (s_instance == null) Boot();
        if (s_instance != null) s_instance.Begin(Mathf.Max(1, floorNumber), true);
    }

    /// <summary>10 層（塔の頂）か。</summary>
    public static bool IsTowerTop(int floorNumber) => floorNumber == TowerTopFloor;

    /// <summary>「恵み: A ×2、B」の 1 行。名前と層数の組が 1 つも無ければ空。</summary>
    public static string BuildBoonLine(System.Collections.Generic.IList<string> names, System.Collections.Generic.IList<int> stacks)
    {
        if (names == null || stacks == null) return string.Empty;
        var sb = new System.Text.StringBuilder();
        int n = Mathf.Min(names.Count, stacks.Count);
        for (int i = 0; i < n; i++)
        {
            if (stacks[i] <= 0) continue;
            if (sb.Length > 0) sb.Append(GameStrings.T("、", ", ", ", "));
            sb.Append(names[i]);
            if (stacks[i] > 1) sb.Append(" ×").Append(stacks[i]);
        }
        if (sb.Length == 0) return string.Empty;
        return GameStrings.T("恵み: ", "Boons: ", "Bênçãos: ") + sb;
    }

    /// <summary>m:ss または h:mm:ss。死亡画面と同じ書式。</summary>
    public static string FormatTime(float seconds) => SceneLoadStatsFormatter.FormatPlayTime(seconds);

    void OnEnable()
    {
        RunGoal.Changed -= OnGoalChanged;
        RunGoal.Changed += OnGoalChanged;
    }

    void OnDisable()
    {
        RunGoal.Changed -= OnGoalChanged;
    }

    void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
    }

    void OnGoalChanged()
    {
        // ダンジョンを出たらすぐ消す
        if (RunGoal.Depth < 0) Hide();
    }

    void Begin(int floorNumber, bool immediate)
    {
        _floor = floorNumber;
        _forceNow = immediate;
        _timer = immediate ? 0f : DelaySeconds;
        _phase = Phase.Waiting;
        if (_canvas != null) _canvas.enabled = false;
    }

    void Hide()
    {
        _phase = Phase.Idle;
        if (_canvas != null) _canvas.enabled = false;
    }

    void Update()
    {
        if (_phase == Phase.Idle) return;
        float dt = Time.unscaledDeltaTime;

        if (_phase == Phase.Waiting)
        {
            if (_timer > 0f) { _timer -= dt; return; }
            if (!_forceNow && (PlayerInputModeState.IsCinematicBlockActive || !UiPanelStack.IsEmpty)) return;
            StartShow();
            return;
        }

        // Showing
        _timer += dt;
        float a = 1f;
        if (_timer < FadeInSeconds) a = _timer / FadeInSeconds;
        float rest = _showLength - _timer;
        if (rest < FadeOutSeconds) a = Mathf.Min(a, Mathf.Max(0f, rest / FadeOutSeconds));
        _group.alpha = a;
        if (_timer >= _showLength) Hide();
    }

    void StartShow()
    {
        if (_canvas == null) Build();
        bool top = IsTowerTop(_floor);

        if (top)
        {
            _title.text = GameStrings.T("塔を登りきった", "You Climbed the Tower", "Você escalou a torre");
            _sub.text = GameStrings.T("この先は、終わらない層。", "Endless floors lie beyond.", "Além daqui, andares sem fim.");
        }
        else
        {
            string fmt = GameStrings.T("第 {N} 層の主を倒した", "Floor {N} Boss Defeated", "Chefe do Andar {N} derrotado");
            _title.text = fmt.Replace("{N}", _floor.ToString());
            _sub.text = string.Empty;
        }

        float secs = 0f;
        GameSessionState session = GameSessionState.Instance;
        if (session != null && session.HasActiveSlot && session.ActiveSave != null)
            secs = session.ActiveSave.totalPlayTimeSeconds;

        _timeText.text = GameStrings.T("プレイ時間", "Play Time", "Tempo de jogo") + "\n" + FormatTime(secs);
        _killText.text = GameStrings.T("倒した敵", "Enemies Defeated", "Inimigos derrotados") + "\n" + LifeRunCounters.EnemiesDefeated;
        _eatText.text = GameStrings.T("食べた魔法", "Spells Eaten", "Feitiços devorados") + "\n" + LifeRunCounters.SpellsEaten;

        // 塔の頂だけ、取った恵みを 1 行足す（無ければ出さず、帯も広げない）
        string boonLine = string.Empty;
        if (top)
        {
            var names = new System.Collections.Generic.List<string>();
            var stacks = new System.Collections.Generic.List<int>();
            for (int i = 0; i < RunBoons.Count; i++)
            {
                var id = (RunBoonId)i;
                int st = RunBoons.Stacks(id);
                if (st <= 0) continue;
                names.Add(RunBoons.NameOf(id));
                stacks.Add(st);
            }
            boonLine = BuildBoonLine(names, stacks);
        }
        bool hasBoons = boonLine.Length > 0;
        _boonText.text = boonLine;
        _boonText.gameObject.SetActive(hasBoons);
        _band.sizeDelta = new Vector2(BandWidth, hasBoons ? BandHeight + BoonLineExtra : BandHeight);
        // 3 項目は下端アンカーなので、恵みの行がある時は行の分だけ持ち上げる
        float statY = 18f + (hasBoons ? BoonLineExtra : 0f);
        foreach (TextMeshProUGUI st in new[] { _timeText, _killText, _eatText })
            st.rectTransform.anchoredPosition = new Vector2(st.rectTransform.anchoredPosition.x, statY);

        _showLength = top ? TopShowSeconds : ShowSeconds;
        _timer = 0f;
        _group.alpha = 0f;
        _canvas.enabled = true;
        _phase = Phase.Showing;
    }

    void Build()
    {
        _canvas = SpellEaterUiKit.OverlayCanvas("BossClearCardCanvas", SortOrder);
        _canvas.transform.SetParent(transform, false);
        _group = _canvas.gameObject.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;

        Image band = SpellEaterUiKit.Img("Band", _canvas.transform, new Color(0.05f, 0.04f, 0.03f, 0.6f));
        RectTransform bt = band.rectTransform;
        _band = bt;
        bt.anchorMin = bt.anchorMax = new Vector2(0.5f, 1f);
        bt.pivot = new Vector2(0.5f, 1f);
        bt.anchoredPosition = new Vector2(0f, -TopMargin);
        bt.sizeDelta = new Vector2(BandWidth, BandHeight);

        _title = SpellEaterUiKit.Text("Title", bt, "", 54f, UiTheme.TextStrong, TextAlignmentOptions.Center);
        Place(_title.rectTransform, 0.5f, 1f, new Vector2(0f, -22f), new Vector2(BandWidth - 40f, 66f));

        _sub = SpellEaterUiKit.Text("Sub", bt, "", 28f, UiTheme.TextStrong, TextAlignmentOptions.Center);
        Place(_sub.rectTransform, 0.5f, 1f, new Vector2(0f, -88f), new Vector2(BandWidth - 40f, 40f));

        _timeText = MakeStat("Time", bt, -340f);
        _killText = MakeStat("Kills", bt, 0f);
        _eatText = MakeStat("Eaten", bt, 340f);

        // 恵みの行（3 項目の下。帯の下端に置く。2 行まで折り返し、超えたら省略）
        _boonText = SpellEaterUiKit.Text("Boons", bt, "", 22f, UiTheme.TextStrong, TextAlignmentOptions.Center);
        _boonText.enableWordWrapping = true;
        _boonText.maxVisibleLines = 2;
        _boonText.overflowMode = TextOverflowModes.Ellipsis;
        Place(_boonText.rectTransform, 0.5f, 0f, new Vector2(0f, 8f), new Vector2(BandWidth - 60f, 58f));
        _boonText.gameObject.SetActive(false);
    }

    static TextMeshProUGUI MakeStat(string name, Transform parent, float x)
    {
        TextMeshProUGUI t = SpellEaterUiKit.Text(name, parent, "", 26f, UiTheme.TextStrong, TextAlignmentOptions.Center);
        t.enableWordWrapping = false;
        Place(t.rectTransform, 0.5f, 0f, new Vector2(x, 18f), new Vector2(320f, 74f));
        return t;
    }

    // 下端 or 上端アンカーで位置と大きさを決める
    static void Place(RectTransform rt, float ax, float ay, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
        rt.pivot = new Vector2(0.5f, ay);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }
}
