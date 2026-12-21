using DungeonGen;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 層に着いたときの「層の名前」カード（2026-10-15）。
///
///   ◆──◆──◇──◇──[ボスの影]      2 / 5
///            亡き者の層
///   ─── かつて、登ろうとした者たち ───
///
/// ・層の名前（銘）と副題は GameStrings の floor.name.{depth} / floor.sub.{depth}。無い層は「第 N 層」だけ出す
/// ・上の列は「次のボス層までの道のり」。今いる層が光り、最後の枠にボスの影（会うまでは影のまま）
/// ・出している間は <see cref="IsShowing"/> が立つ。目標の帯（QuestTrackerHud）はこれが消えてから出る
///   → 「層の名前 → この層でやること」の順に見せる
///
/// シーンに置かなくてよい（ゲーム開始時に自分で作る）。<see cref="RunGoal"/> の層が変わったら出す。
/// </summary>
public sealed class FloorTitleCard : MonoBehaviour
{
    const string BossSilhouettePath = "FloorTitle/BossSilhouette_Majak";

    const float FadeInSeconds = 0.55f;
    const float HoldSeconds = 2.8f;
    const float FadeOutSeconds = 0.7f;
    const float DelayAfterUnblock = 0.5f;
    const float TrackY = 122f;

    static FloorTitleCard s_instance;

    /// <summary>カードを出している（または出す番を待っている）間 true。</summary>
    public static bool IsShowing { get; private set; }

    /// <summary>
    /// 層に着いてから、目標が出て鍵へのカメラが終わるまで（10/16）。この間はレバーを引けない。
    /// 目標が出る前に扉を開けると、カメラの間に敵が寄ってきて、戻った瞬間に無防備で殴られるため。
    /// </summary>
    public static bool IsIntroPending { get; private set; }

    /// <summary>目標の帯が出てから、鍵へのカメラが飛ぶまでの間（帯を読ませる）。</summary>
    const float QuestThenShotDelay = 1.0f;

    int pendingDepth = -1;
    Coroutine running;

    CanvasGroup group;
    RectTransform card;
    TextMeshProUGUI nameLabel;
    TextMeshProUGUI subLabel;
    TextMeshProUGUI ornamentLabel; // 日本語表示のとき、名前の上に小さく添える英語名（10/16）
    TextMeshProUGUI progressLabel;
    TextMeshProUGUI newsLabel; // 区切りの「新しく出る」「この層の性質」（2026-11-14 FloorSectionPlan）
    Image subLineLeft;
    Image subLineRight;
    RectTransform track;
    Sprite bossSprite;

    // ---------------------------------------------------------------- 起動

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("FloorTitleCard");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<FloorTitleCard>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_instance = null;
        IsShowing = false;
        IsIntroPending = false;
    }

    void Awake()
    {
        Build();
        group.alpha = 0f;
        RunGoal.Changed += HandleDepthChanged;
        // 起動より先に層が決まっていた場合
        if (RunGoal.Depth >= 0)
            HandleDepthChanged();
    }

    void OnDestroy()
    {
        RunGoal.Changed -= HandleDepthChanged;
        if (s_instance == this)
        {
            s_instance = null;
            IsShowing = false;
            IsIntroPending = false;
        }
    }

    void HandleDepthChanged()
    {
        int depth = RunGoal.Depth;
        if (depth < 0)
        {
            // ダンジョンを出た。出しかけのカードは捨てる
            pendingDepth = -1;
            if (running != null)
                StopCoroutine(running);
            KeyRevealShot.Abort();
            running = null;
            group.alpha = 0f;
            IsShowing = false;
            IsIntroPending = false;
            return;
        }

        pendingDepth = depth;
        IsIntroPending = true;
        IsShowing = true; // 待っている間も目標の帯を先に出さない
        if (running != null)
            StopCoroutine(running);
        KeyRevealShot.Abort();
        running = StartCoroutine(CoShow());
    }

    // ---------------------------------------------------------------- 表示

    static bool IsBlocked() =>
        UiPanelBlockState.IsBlocked
        || !UiPanelStack.IsEmpty
        || GameplayGuideDirector.ShouldSuppressObjectiveUi();

    IEnumerator CoShow()
    {
        group.alpha = 0f;

        // ロード・演出が明けるまで待ち、明けてから少し間を置く
        float calm = 0f;
        while (calm < DelayAfterUnblock)
        {
            calm = IsBlocked() ? 0f : calm + Time.unscaledDeltaTime;
            yield return null;
        }

        int depth = pendingDepth;
        if (depth < 0)
        {
            IsShowing = false;
            IsIntroPending = false;
            running = null;
            yield break;
        }

        Fill(depth);

        float t = 0f;
        while (t < FadeInSeconds)
        {
            t += Time.unscaledDeltaTime;
            float e = EaseOutCubic(t / FadeInSeconds);
            group.alpha = e;
            card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, e);
            nameLabel.characterSpacing = Mathf.Lerp(28f, 10f, e);
            yield return null;
        }

        group.alpha = 1f;
        card.localScale = Vector3.one;
        nameLabel.characterSpacing = 10f;

        float hold = 0f;
        while (hold < HoldSeconds)
        {
            // 途中でメニューなどが開いたら、その間は止めておく
            if (IsBlocked())
            {
                group.alpha = 0f;
                yield return null;
                continue;
            }

            group.alpha = 1f;
            hold += Time.unscaledDeltaTime;
            PulseCurrent(hold);
            yield return null;
        }

        t = 0f;
        while (t < FadeOutSeconds)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = 1f - EaseOutCubic(t / FadeOutSeconds);
            yield return null;
        }

        group.alpha = 0f;

        // カードが消えたら層の目標の帯を出す。ここまではプレイヤーは動ける（10/16）
        IsShowing = false;

        // 目標が出たら、すぐ操作を止める → 少し読ませる → カメラが鍵まで飛んでいき、見せたら戻ってくる（10/16）
        // 「鍵を手に入れろ」が今の目標になるまで待つ。1 層の「渦に触れろ」など、先にやることがある間は映さない（10/16）
        // 鍵の無い層（施錠されていない・もう鍵を持っている）は待たない。待ち続けるとレバーが永久に引けなくなる
        while (!IsKeyObjectiveCurrent() && FloorKeyState.IsLayerLocked && !FloorKeyState.HasKey)
            yield return null;

        bool skipShot = KeyRevealShot.SkipNextBecauseRespawn;
        KeyRevealShot.SkipNextBecauseRespawn = false;
        if (!skipShot && IsKeyObjectiveCurrent() && KeyRevealShot.HasTarget())
        {
            while (UiPanelBlockState.IsBlocked || !UiPanelStack.IsEmpty)
                yield return null;
            // ドレインホールの取得演出のすぐ後なら、少し操作させてから映す（取得 → 目標 → 鍵持ちの 3 連続にしない。2026-10-17）
            DrainFairySettings fairySet = DrainFairySettings.Load();
            float gap = fairySet != null ? fairySet.keyShotGapAfterRitual : 0f;
            if (gap > 0f)
            {
                while (DungeonGen.DrainOrbRitualDirector.IsPlaying)
                    yield return null;
                float last = DungeonGen.DrainOrbRitualDirector.LastEndUnscaledTime;
                while (last >= 0f && Time.unscaledTime - last < gap)
                    yield return null;
            }
            KeyRevealShot.Hold();
            float wait = 0f;
            while (wait < QuestThenShotDelay)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
            yield return KeyRevealShot.Play(this, depth);
        }

        IsIntroPending = false;
        running = null;
    }

    const string KeyObjectiveTextKey = "quest.main.get_key";

    /// <summary>目標の帯にいま「鍵を手に入れろ」が出ているか。</summary>
    static bool IsKeyObjectiveCurrent()
    {
        QuestInstance current = QuestLog.GetCurrent();
        return current != null && current.CurrentStep != null && current.CurrentStep.TextKey == KeyObjectiveTextKey;
    }

    Image currentNode;

    void PulseCurrent(float time)
    {
        if (currentNode == null)
            return;
        float w = Mathf.Sin(time * Mathf.PI * 2f * 0.9f) * 0.5f + 0.5f;
        currentNode.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 1.25f, w);
    }

    void Fill(int depth)
    {
        int floor = depth + 1;

        // ボス層は銘を付けない（数字だけ）。体験版はボス層が 3 層目になり、depth 2 の銘「魔法仕掛けの層」が出てしまうため（2026-10-20）
        string key = DungeonGen.DungeonBossFloorRule.IsBossDepth(depth) ? "boss"
            : DungeonGen.FieldLayerRule.IsFieldDepth(depth) ? "field" // 野外の層（2026-10-26。文言は仮）
            : depth.ToString();
        string name;
        if (!GameStrings.TryGet("floor.name." + key, out name) || string.IsNullOrEmpty(name))
            name = GameStrings.Format("dungeon.depth_label", floor);
        string sub;
        if (!GameStrings.TryGet("floor.sub." + key, out sub))
            sub = "";

        nameLabel.text = name;

        // 日本語のときは英語名を飾りとして上に添える（英語のときは名前そのものが英語なので出さない）
        string ornament = GameStrings.IsLatin   // ポルトガル語も名前がラテン文字なので英語の飾りは出さない
            ? ""
            : GameStrings.GetIn(GameLanguage.English, "floor.name." + key);
        ornamentLabel.text = string.IsNullOrEmpty(ornament) ? "" : ornament.ToUpperInvariant();
        ornamentLabel.gameObject.SetActive(!string.IsNullOrEmpty(ornament));
        subLabel.text = sub;
        bool hasSub = !string.IsNullOrEmpty(sub);
        subLabel.gameObject.SetActive(hasSub);
        subLineLeft.gameObject.SetActive(hasSub);
        subLineRight.gameObject.SetActive(hasSub);
        if (hasSub)
        {
            float half = Mathf.Min(subLabel.preferredWidth, 760f) * 0.5f + 26f;
            subLineLeft.rectTransform.anchoredPosition = new Vector2(-half - 60f, subLabel.rectTransform.anchoredPosition.y);
            subLineRight.rectTransform.anchoredPosition = new Vector2(half + 60f, subLabel.rectTransform.anchoredPosition.y);
        }

        string news = FloorSectionPlan.ArrivalNews(depth);
        if (newsLabel != null)
        {
            newsLabel.text = news;
            newsLabel.gameObject.SetActive(!string.IsNullOrEmpty(news));
        }

        BuildTrack(floor);
    }

    // ---------------------------------------------------------------- 道のりの列

    void BuildTrack(int floor)
    {
        for (int i = track.childCount - 1; i >= 0; i--)
            Destroy(track.GetChild(i).gameObject);
        currentNode = null;

        int target = RunGoal.TargetFloorNumber;
        int interval = DungeonGen.DungeonBossFloorRule.Interval;
        if (target <= 0 || interval <= 0)
        {
            progressLabel.text = "";
            return;
        }

        int start = target - interval + 1;
        const float step = 74f;
        float width = step * (interval - 1);
        float x0 = -width * 0.5f;

        // 線（済んだ所は真鍮、まだの所は暗く）
        float doneX = x0 + step * (floor - start);
        Image lineAll = NewImage("Line", track, new Vector2(0f, 0f), new Vector2(width, 2f));
        lineAll.color = UiTheme.WithAlpha(UiTheme.BrassDim, 0.45f);
        if (floor > start)
        {
            Image lineDone = NewImage("LineDone", track, new Vector2(x0 + (doneX - x0) * 0.5f, 0f), new Vector2(doneX - x0, 2f));
            lineDone.color = UiTheme.Brass;
        }

        for (int f = start; f <= target; f++)
        {
            float x = x0 + step * (f - start);
            if (f == target)
            {
                // ボス層: 影。今いるのがボス層なら赤く光らせる
                Image boss = NewImage("Boss", track, new Vector2(x, 10f), new Vector2(80f, 80f));
                boss.sprite = BossSprite;
                boss.preserveAspect = true;
                if (boss.sprite == null)
                {
                    boss.sprite = UiTheme.Diamond;
                    boss.color = UiTheme.Enemy;
                    boss.rectTransform.sizeDelta = new Vector2(26f, 26f);
                }
                if (f == floor)
                    currentNode = boss;
                continue;
            }

            bool passed = f < floor;
            bool current = f == floor;
            Image node = NewImage("Node" + f, track, new Vector2(x, 0f), current ? new Vector2(22f, 22f) : new Vector2(16f, 16f));
            node.sprite = passed || current ? UiTheme.Diamond : UiTheme.DiamondFrame;
            if (node.sprite == null)
                node.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            node.color = current ? UiTheme.BrassLight : passed ? UiTheme.Brass : UiTheme.WithAlpha(UiTheme.BrassDim, 0.8f);
            if (current)
                currentNode = node;
        }

        progressLabel.text = GameStrings.Format("floor.progress", floor, target);
        progressLabel.rectTransform.anchoredPosition = new Vector2(width * 0.5f + 100f, TrackY);
    }

    Sprite BossSprite
    {
        get
        {
            if (bossSprite == null)
                bossSprite = Resources.Load<Sprite>(BossSilhouettePath);
            return bossSprite;
        }
    }

    // ---------------------------------------------------------------- 組み立て

    void Build()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 450;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        group = gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        card = NewRect("Card", (RectTransform)transform, new Vector2(0f, 250f), new Vector2(1400f, 300f));

        // 地: 横に抜ける暗い帯（明るい部屋でも文字が沈まない）
        Image band = NewImage("Band", card, new Vector2(0f, -10f), new Vector2(1300f, 240f));
        band.sprite = BandSprite;
        band.color = UiTheme.WithAlpha(UiTheme.Ink, 0.72f);

        track = NewRect("Track", card, new Vector2(0f, TrackY), new Vector2(800f, 80f));

        // 道のりの列は層ごとに作り直すので、数字は列の外に置く
        progressLabel = NewLabel("Progress", card, new Vector2(0f, TrackY), new Vector2(140f, 40f));
        UiTheme.StyleNumeric(progressLabel, UiTheme.TextSub);
        progressLabel.fontSize = 26f;

        nameLabel = NewLabel("Name", card, new Vector2(0f, 4f), new Vector2(1300f, 96f));
        nameLabel.font = UiTheme.FontHeading != null ? UiTheme.FontHeading : nameLabel.font;
        nameLabel.color = UiTheme.TextStrong;
        nameLabel.fontSize = 72f;
        nameLabel.characterSpacing = 10f;

        ornamentLabel = NewLabel("Ornament", card, new Vector2(0f, 64f), new Vector2(1300f, 34f));
        var display = Resources.Load<TMP_FontAsset>("UiTheme/Fonts/CinzelDecorative-Bold SDF");
        if (display != null)
            ornamentLabel.font = display;
        ornamentLabel.color = UiTheme.WithAlpha(UiTheme.BrassLight, 0.85f);
        ornamentLabel.fontSize = 24f;
        ornamentLabel.characterSpacing = 14f;

        subLabel = NewLabel("Sub", card, new Vector2(0f, -70f), new Vector2(1000f, 44f));
        UiTheme.StyleBody(subLabel, UiTheme.BrassLight);
        subLabel.fontSize = 28f;
        subLabel.characterSpacing = 6f;

        subLineLeft = NewImage("SubLineL", card, new Vector2(-300f, -70f), new Vector2(110f, 2f));
        subLineRight = NewImage("SubLineR", card, new Vector2(300f, -70f), new Vector2(110f, 2f));
        subLineLeft.color = subLineRight.color = UiTheme.WithAlpha(UiTheme.Brass, 0.75f);

        newsLabel = NewLabel("News", card, new Vector2(0f, -116f), new Vector2(1300f, 40f));
        UiTheme.StyleBody(newsLabel, new Color(1f, 0.82f, 0.45f, 1f));
        newsLabel.fontSize = 26f;
        newsLabel.gameObject.SetActive(false);
    }

    static Sprite s_band;

    /// <summary>左右が抜ける帯（中央が濃い）。</summary>
    static Sprite BandSprite
    {
        get
        {
            if (s_band != null)
                return s_band;
            const int w = 256, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                float ay = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(v, 1f - v) / 0.35f));
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    float ax = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.42f));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, ax * ay));
                }
            }
            tex.Apply();
            s_band = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            return s_band;
        }
    }

    static RectTransform NewRect(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    static Image NewImage(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var img = NewRect(name, parent, pos, size).gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        return img;
    }

    static TextMeshProUGUI NewLabel(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var label = NewRect(name, parent, pos, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        return label;
    }

    static float EaseOutCubic(float t)
    {
        t = Mathf.Clamp01(t);
        return 1f - Mathf.Pow(1f - t, 3f);
    }
}
