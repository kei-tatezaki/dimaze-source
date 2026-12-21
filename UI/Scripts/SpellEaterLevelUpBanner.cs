using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スペルイーターのレベルが上がった時の大きな知らせ（2026-11-18 本人「レベル上がっても気がつかなかった」）。
/// 画面の上寄り中央に帯を出す（見出し・魔力の上限の増え方・枝を伸ばせる案内）。音は SpellEaterLevelUpFx が鳴らすので鳴らさない。
/// 時間は止めず、操作も奪わない（raycastTarget false）。プレハブ不要で実行時に Canvas を作る。
/// </summary>
public sealed class SpellEaterLevelUpBanner : MonoBehaviour
{
    /// <summary>安全弁。false なら出さない。</summary>
    public static bool Enabled = true;

    const int SortOrder = 46;
    const float SlideSeconds = 0.25f, SlideDistance = 24f;
    const float BumpSeconds = 0.3f, BumpScale = 1.15f;
    const float CountSeconds = 0.4f;
    const float ShowSeconds = 4f, FadeOutSeconds = 0.6f;
    const float MaxWaitSeconds = 20f;
    const float BandWidth = 1000f, TopMargin = 150f;
    static readonly Color EaterPurple = new Color(0.85f, 0.55f, 1f);

    enum Phase { Idle, Waiting, Showing }

    static SpellEaterLevelUpBanner s_instance;
    static int s_seenLevel = -1;

    Canvas _canvas;
    CanvasGroup _group;
    RectTransform _band, _gold1, _gold2;
    TextMeshProUGUI _title, _capLine, _hint;
    Phase _phase = Phase.Idle;
    float _timer;      // Showing: 出てからの秒。Waiting: 待った秒
    bool _forceNow;
    int _level, _points;
    bool _hasCap;
    float _oldCap, _newCap;       // 上限の表示（古い・新しい）
    float _countFrom, _countT;    // 新しい数字の数え上がり
    float _bumpT;                 // 見出しの弾み

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        SpellEaterTree.PointGained -= OnPointGained;
        SpellEaterTree.PointGained += OnPointGained;
        SpellEaterTree.Changed -= OnTreeChanged;
        SpellEaterTree.Changed += OnTreeChanged;
        s_seenLevel = SpellEaterTree.EaterLevel;
        if (s_instance != null) return;
        var go = new GameObject("__SpellEaterLevelUpBanner");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellEaterLevelUpBanner>();
    }

    // Changed は PointGained の後に来るので、ここで見たレベルを更新すれば次の発火で古いレベルが分かる。
    // スロットの読み込み（Import / ResetToEmpty）は PointGained を鳴らさず Changed だけ鳴るので、帯は出ずにレベルだけ追いつく
    static void OnTreeChanged() { s_seenLevel = SpellEaterTree.EaterLevel; }

    static void OnPointGained()
    {
        int now = SpellEaterTree.EaterLevel;
        int prev = (s_seenLevel >= 0 && s_seenLevel < now) ? s_seenLevel : now - 1;
        s_seenLevel = now;
        if (!Enabled || RunGoal.Depth < 0) return;
        if (s_instance == null) Boot();
        if (s_instance == null) return;

        bool hasCap = PlayerMana.NoHoardRules && PlayerMana.LevelCapEnabled
            && PlayerMana.LevelCapBonusFor(now) > PlayerMana.LevelCapBonusFor(prev);
        float newCap = PlayerMana.Cap;
        float oldCap = newCap - (PlayerMana.LevelCapBonusFor(now) - PlayerMana.LevelCapBonusFor(prev));
        s_instance.Request(now, hasCap, oldCap, newCap, SpellEaterTree.Points, false);
    }

    /// <summary>確認用。条件待ちをせず即表示。oldCap と newCap が同じなら上限の行は出さない。</summary>
    public static void DebugShow(int level, int oldCap, int newCap, int points)
    {
        if (s_instance == null) Boot();
        if (s_instance != null) s_instance.Request(level, newCap > oldCap, oldCap, newCap, points, true);
    }

    void Request(int level, bool hasCap, float oldCap, float newCap, int points, bool immediate)
    {
        if (_phase != Phase.Idle)
        {
            // 続けて上がった: 古い値は最初のまま、数字を更新して時間を延ばす
            float shown = CurrentCountValue();
            if (hasCap)
            {
                if (!_hasCap) { _oldCap = oldCap; shown = oldCap; }
                _hasCap = true;
                _countFrom = shown;
                _newCap = newCap;
                _countT = 0f;
            }
            _level = level;
            _points = points;
            if (_phase == Phase.Showing)
            {
                _timer = Mathf.Max(_timer, 0f) > SlideSeconds ? SlideSeconds : _timer;   // 表示時間を延長（フェードインはやり直さない）
                _bumpT = 0f;
                ApplyTexts();
            }
            return;
        }
        _level = level; _points = points;
        _hasCap = hasCap; _oldCap = oldCap; _newCap = newCap;
        _countFrom = oldCap; _countT = 0f;
        _forceNow = immediate;
        _timer = 0f;
        _phase = Phase.Waiting;
        if (_canvas != null) _canvas.enabled = false;
    }

    void OnEnable()
    {
        RunGoal.Changed -= OnGoalChanged;
        RunGoal.Changed += OnGoalChanged;
    }

    void OnDisable() { RunGoal.Changed -= OnGoalChanged; }

    void OnDestroy() { if (s_instance == this) s_instance = null; }

    void OnGoalChanged() { if (RunGoal.Depth < 0) Hide(); }

    void Hide()
    {
        _phase = Phase.Idle;
        if (_canvas != null) _canvas.enabled = false;
    }

    float CurrentCountValue()
    {
        float k = Mathf.Clamp01(_countT / CountSeconds);
        return Mathf.Lerp(_countFrom, _newCap, 1f - (1f - k) * (1f - k));
    }

    static float EaseOut(float k) { k = Mathf.Clamp01(k); return 1f - (1f - k) * (1f - k) * (1f - k); }

    void Update()
    {
        if (_phase == Phase.Idle) return;
        float dt = Time.unscaledDeltaTime;

        if (_phase == Phase.Waiting)
        {
            if (!_forceNow)
            {
                if (RunGoal.Depth < 0) { Hide(); return; }
                if (PlayerInputModeState.IsCinematicBlockActive || !UiPanelStack.IsEmpty)
                {
                    _timer += dt;
                    if (_timer > MaxWaitSeconds) Hide();   // 待ちすぎた分は捨てる
                    return;
                }
            }
            StartShow();
            return;
        }

        // Showing
        _timer += dt;
        _bumpT += dt;
        _countT += dt;
        float total = SlideSeconds + ShowSeconds + FadeOutSeconds;
        float a = Mathf.Clamp01(_timer / SlideSeconds);
        float rest = total - _timer;
        if (rest < FadeOutSeconds) a = Mathf.Min(a, Mathf.Max(0f, rest / FadeOutSeconds));
        _group.alpha = a;
        _band.anchoredPosition = new Vector2(0f, -TopMargin - SlideDistance * (1f - EaseOut(_timer / SlideSeconds)));
        float bump = Mathf.Lerp(BumpScale, 1f, EaseOut(_bumpT / BumpSeconds));
        _title.rectTransform.localScale = new Vector3(bump, bump, 1f);
        if (_hasCap && _countT <= CountSeconds + dt) ApplyCapLine();
        if (_timer >= total) Hide();
    }

    void StartShow()
    {
        if (_canvas == null) Build();
        ApplyTexts();
        _timer = 0f; _bumpT = 0f; _countT = 0f;
        _group.alpha = 0f;
        _canvas.enabled = true;
        _phase = Phase.Showing;
    }

    void ApplyTexts()
    {
        _title.text = GameStrings.T("スペルイーター Lv ", "Spell Eater Lv ", "Spell Eater Nv ") + _level;
        ApplyCapLine();
        bool hasHint = _points > 0;
        _hint.gameObject.SetActive(hasHint);
        if (hasHint)
        {
            string fmt = GameStrings.T("バックパックを開いて枝を伸ばそう（ポイント {P}）",
                "Open the Backpack to grow a branch (points: {P})",
                "Abra a Mochila para crescer um ramo (pontos: {P})");
            _hint.text = fmt.Replace("{P}", _points.ToString());
        }
        // 上限の行が無い時は帯を詰める
        float h = _hasCap ? 184f : 140f;
        _band.sizeDelta = new Vector2(BandWidth, h);
        _capLine.gameObject.SetActive(_hasCap);
        _hint.rectTransform.anchoredPosition = new Vector2(0f, _hasCap ? -138f : -94f);
    }

    void ApplyCapLine()
    {
        if (!_hasCap) return;
        string fmt = GameStrings.T("魔力の上限 {old} → {new}", "Max mana {old} → {new}", "Mana máxima {old} → {new}");
        _capLine.text = fmt.Replace("{old}", Mathf.RoundToInt(_oldCap).ToString())
                           .Replace("{new}", Mathf.RoundToInt(CurrentCountValue()).ToString());
    }

    void Build()
    {
        _canvas = SpellEaterUiKit.OverlayCanvas("SpellEaterLevelUpBannerCanvas", SortOrder);
        _canvas.transform.SetParent(transform, false);
        _group = _canvas.gameObject.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;

        Image band = SpellEaterUiKit.Img("Band", _canvas.transform, new Color(0.05f, 0.04f, 0.03f, 0.82f));
        RectTransform bt = band.rectTransform;
        _band = bt;
        bt.anchorMin = bt.anchorMax = new Vector2(0.5f, 1f);
        bt.pivot = new Vector2(0.5f, 1f);
        bt.anchoredPosition = new Vector2(0f, -TopMargin);
        bt.sizeDelta = new Vector2(BandWidth, 184f);

        // 上下の細い金の線
        Image g1 = SpellEaterUiKit.Img("GoldTop", bt, UiTheme.Brass);
        _gold1 = g1.rectTransform;
        _gold1.anchorMin = new Vector2(0f, 1f); _gold1.anchorMax = new Vector2(1f, 1f);
        _gold1.pivot = new Vector2(0.5f, 1f); _gold1.anchoredPosition = Vector2.zero; _gold1.sizeDelta = new Vector2(0f, 3f);
        Image g2 = SpellEaterUiKit.Img("GoldBottom", bt, UiTheme.Brass);
        _gold2 = g2.rectTransform;
        _gold2.anchorMin = new Vector2(0f, 0f); _gold2.anchorMax = new Vector2(1f, 0f);
        _gold2.pivot = new Vector2(0.5f, 0f); _gold2.anchoredPosition = Vector2.zero; _gold2.sizeDelta = new Vector2(0f, 3f);

        _title = SpellEaterUiKit.Text("Title", bt, "", 56f, EaterPurple, TextAlignmentOptions.Center);
        Place(_title.rectTransform, new Vector2(0f, -14f), new Vector2(BandWidth - 40f, 70f));

        _capLine = SpellEaterUiKit.Text("CapLine", bt, "", 34f, UiTheme.BrassLight, TextAlignmentOptions.Center);
        Place(_capLine.rectTransform, new Vector2(0f, -88f), new Vector2(BandWidth - 40f, 44f));

        _hint = SpellEaterUiKit.Text("Hint", bt, "", 22f, UiTheme.TextStrong, TextAlignmentOptions.Center);
        Place(_hint.rectTransform, new Vector2(0f, -138f), new Vector2(BandWidth - 20f, 32f));
    }

    // 上端アンカーで位置と大きさを決める
    static void Place(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }
}
