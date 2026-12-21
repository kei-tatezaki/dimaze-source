using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 体験版の終わり。ボスの登場演出が終わった瞬間に暗転し、ウィッシュリストへ誘導する。
///
/// 設計の根拠:
/// 体験版の転換率は「終了画面にウィッシュリストのボタンがあるかどうか」で 5〜10 ポイント変わる。
/// 終了画面はプレイヤーの熱量が最も高い瞬間なので、<b>ここを逃すと他で取り返せない</b>。
/// だからボスを出したら戦わせず、姿を見せた直後に切る。
/// 戦わせてしまうと製品版で売る物をその場で配ることになる。
///
/// 演出は <see cref="GameOverSequenceController"/> と同じ作りにしてある（自前 Canvas）。
/// 見た目はプレハブ（<see cref="DemoEndingCanvasView"/>、UI/Resources/RuntimeUi/DemoEndingCanvasView.prefab）。
///
/// <b>TGS 版（DIMAZE_TGS）だけは逆の設計にする。</b>
/// 展示台の前にいるのはウィッシュリストを押せる環境ではない
/// （Steam に自分のアカウントでログインしていないし、その場でストアを開かせても意味がない）。
/// それより重要なのは<b>次の客がすぐ遊べる状態に戻ること</b>。
/// ボタンを 1 つでも出すと、遊び終えた客が席を立った後そのまま放置され、
/// スタッフが毎回リセットしに行くことになる。
/// なのでウィッシュリストのボタンは作らず、文言を見せてから自動でタイトルへ戻す。
/// </summary>
public class DemoEndingSequenceController : MonoBehaviour
{
    public static DemoEndingSequenceController Instance { get; private set; }

    /// <summary>体験版終了演出の再生中か。二重発火や入力の抜けを防ぐために公開する。</summary>
    public static bool IsPlaying { get; private set; }

    [Header("尺")]
    [Tooltip("ボスを見せてから暗転を始めるまでの間（秒）。\n" +
             "この間は既に世界が止まっているので、動かない止め絵として見える。\n" +
             "着地直後に切ると『何か出た』で終わるので、顔を見る時間を取る。")]
    [SerializeField, Min(0f)] float revealHoldSeconds = 1.6f;
    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.9f;
    [SerializeField, Min(0.05f)] float panelFadeInSeconds = 0.7f;
#if !DIMAZE_TGS
    [Tooltip("ボタンが押せるようになるまでの間。暗転直後の誤爆を防ぐ。")]
    [SerializeField, Min(0f)] float inputLockSeconds = 0.5f;
#endif

    [Header("文言")]
#if DIMAZE_TGS
    // TGS 版はボスを倒していないので CLEAR とは言わない（TGS2026_DemoBuild_Design.md §8-2）。
    // 倒せなかったことを弱点ではなく「この先がある」という引きとして出す。
    // 「—」と長音「ー」が同じ横棒に見えて「マジャ—ク」と読めてしまうので、記号を挟まない。
    [SerializeField] string headerText = "マジャークに到達";
    [SerializeField] string bodyText = "この先は製品版で。";
#else
    [SerializeField] string headerText = "体験版はここまで";
    [SerializeField] string bodyText = "この先で、ボスと戦える。";
#endif

    [Tooltip("クリア時間の書式。{0} に h:mm:ss が入る。\n" +
             "空にすると行ごと出さない。")]
#if DIMAZE_TGS
    [SerializeField] string clearTimeFormat = "到達タイム {0}";
#else
    [SerializeField] string clearTimeFormat = "クリア時間 {0}";
#endif
#if !DIMAZE_TGS
    [SerializeField] string toTitleLabel = "タイトルへ";
    // ウィッシュリストの文言・開き先は WishlistPrompt に集約した（死亡画面・タイトル・ポーズと共通）。
#endif

    [Header("遷移先")]
    [SerializeField] string titleSceneName = TitleSceneIntent.TitleScene;

#if DIMAZE_TGS
    [Header("TGS 版")]
    [Tooltip("案内を出してから自動でタイトルへ戻るまでの間（秒）。\n" +
             "短すぎると文言が読めず、長すぎると次の客を待たせる。")]
    // 5 秒だと QR をスマホで読む前に消える。読む・撮る・席を立つまでを 12 秒で見る。
    [SerializeField, Min(0.5f)] float tgsAutoReturnSeconds = 12f;

    [Header("TGS 版 — 記録")]
    [Tooltip("稼いだゴールドの書式。{0} に金額。空にすると行ごと出さない。")]
    [SerializeField] string tgsGoldFormat = "稼いだゴールド {0:N0} G";

    [Tooltip("本日のベストの書式。{0} に h:mm:ss。")]
    [SerializeField] string tgsBestFormat = "本日のベスト {0}";

    [Tooltip("本日のベストを更新したときに、ベストの行の代わりに出す文言。")]
    [SerializeField] string tgsNewBestText = "本日のベスト更新！";

    [Header("TGS 版 — Next Fest の告知")]
    [Tooltip("QR の上に出す告知。空にすると行ごと出さない。\n"
        + "Steam Next Fest 2026年10月版は 10/19 10:00 PDT 〜 10/26 10:00 PDT ＝ 日本時間 10/20(火) 2:00 〜 10/27(火) 2:00。")]
    [SerializeField] string tgsNextFestText = "10月20日から Steam Next Fest で体験版を配信！";
    [SerializeField, Min(10f)] float tgsNextFestFontSize = 32f;

    [Header("TGS 版 — QR")]
    [Tooltip("Resources 配下の QR 画像（拡張子なし）。見つからなければ QR の段ごと出さない。")]
    [SerializeField] string tgsQrResourcePath = "TgsStoreQr";
    [SerializeField] string tgsQrCaption = "Steam ページ（ウィッシュリスト）はこちら";
    [SerializeField, Min(64f)] float tgsQrSize = 220f;
#endif

    // 自前カーソルの直下に潜り込ませる（GameOver と同じ理由）。
    const int CanvasSortingOrder = 32759;

    DemoEndingCanvasView _view;
    Canvas _canvas;
    Image _fadeImage;
    CanvasGroup _panelGroup;
    TextMeshProUGUI _clearTimeLabel;
#if DIMAZE_TGS
    TextMeshProUGUI _goldLabel;
    TextMeshProUGUI _bestLabel;
    TextMeshProUGUI _nextFestLabel;
    int _earnedGold;
    float _previousBestSeconds;
    bool _isNewBest;

    // 真鍮。拠点 UI の「取引の色」（Hub_ShopScene_Design.md §7-1f）。紫は異空間の専用色なので使わない。
    static readonly Color Brass = new Color(0.722f, 0.557f, 0.278f, 1f);
#endif

    /// <summary>
    /// クリアした瞬間のスロット累積プレイ時間（秒）。
    /// <see cref="GameSessionState"/> の計測は unscaledDeltaTime なので、
    /// timeScale を 0 にしてもこの後も伸び続ける。だから <see cref="Play"/> の
    /// 入口で焼き付けて、以降はその値だけを表示する。
    /// </summary>
    float _clearTimeSeconds;
#if !DIMAZE_TGS
    Button _wishlistButton;
    Button _toTitleButton;
#endif

    bool _running;
    bool _leaving;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            IsPlaying = false;
        }
    }

    public static DemoEndingSequenceController EnsureExists(Transform parent = null)
    {
        if (Instance != null)
            return Instance;

        DemoEndingSequenceController existing =
            FindFirstObjectByType<DemoEndingSequenceController>(FindObjectsInactive.Include);
        if (existing != null)
        {
            // 非アクティブのまま返すと Awake 未実行で StartCoroutine に失敗する。
            if (!existing.gameObject.activeSelf)
                existing.gameObject.SetActive(true);

            Instance = existing;
            return existing;
        }

        var go = new GameObject(nameof(DemoEndingSequenceController));
        if (parent != null)
            go.transform.SetParent(parent, false);

        return go.AddComponent<DemoEndingSequenceController>();
    }

    /// <summary>体験版終了演出を開始する。多重呼び出しは無視される。</summary>
    public void Play()
    {
        if (_running)
            return;

        _running = true;
        IsPlaying = true;

        _clearTimeSeconds = ReadActivePlayTimeSeconds();
#if DIMAZE_TGS
        // セーブを消す前・世界を止める前に焼き付ける（クリア時間と同じ理由）。
        _earnedGold = TgsRunRecord.EarnedGold;
        _isNewBest = TgsRunRecord.SubmitArrival(_clearTimeSeconds, out _previousBestSeconds);
#endif

        // ここでセーブを消す。演出を見た時点で体験版は終わりなので、続きは無い。
        //
        // 消さないとスロットに dungeonDepth=4（5 層）が残ったままになり、
        // タイトルの「続きから」がボス部屋の手前に直行する。
        // ボスを見せて終わらせた意味が無くなるうえ、体験版で 5 層だけを
        // 何度でも往復できてしまう。
        //
        // 時刻はフェード開始より前。演出中にウィンドウを閉じられても
        // セーブが生き残らないようにする（TGS 版の無人運用でも同じ理由）。
        // クリア時間は上で焼き付け済みなので、消しても表示は出る。
        WipeSaveForDemoEnd();

        // 世界を即座に止める。
        // 止めないと、暗転している間もウィッシュリスト画面を見ている間も
        // 敵が歩き回り、ボスが動き続ける。「体験版はここまで」と言いながら
        // 裏でゲームが進んでいるのは、終わった感じが出ない。
        //
        // この演出のコルーチンは全部 unscaledDeltaTime で動かしてあるので、
        // timeScale を 0 にしてもフェードもボタンも止まらない。
        Time.timeScale = 0f;

        // GameOver と同じ最上位レイヤー。インベントリ等を一切開かせない。
        UiPanelStack.TryPush(UiPanelStack.Layer.GameOver);

        StartCoroutine(CoRun());
    }

    /// <summary>
    /// アクティブスロットの累積プレイ時間。スロットが無い（デバッグ起動など）なら 0。
    /// クリア時間はセーブに書き戻さない。表示専用の値。
    /// </summary>
    static float ReadActivePlayTimeSeconds()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot || session.ActiveSave == null)
            return 0f;

        return session.ActiveSave.totalPlayTimeSeconds;
    }

    /// <summary>
    /// アクティブスロットを本体・sidecar ごと消す。
    ///
    /// 死亡と同じ <see cref="GameOverReason.Death"/> 経路を通す。
    /// Bankrupt 側はメタ進行（配布ポイント・拡張枠）を書き戻して残すが、
    /// 体験版の終わりで残すものは何も無い。階層だけが残って
    /// 「5 層から始まる体験版」になるのを防ぐのがこの呼び出しの目的。
    ///
    /// <see cref="GameSessionState.WipeActiveSlot"/> は
    /// ActiveSlotIndex も無効化するので、この後どこかで
    /// FlushActiveSlot が走ってもファイルは復活しない。
    /// </summary>
    static void WipeSaveForDemoEnd()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
        {
            // デバッグ起動などスロット無しで到達した場合。消すものが無いだけで異常ではない。
            Debug.Log("[DemoEnding] アクティブスロットが無いので、セーブ削除はしません。");
            return;
        }

        int slot = session.ActiveSlotIndex;
        bool wiped = session.WipeActiveSlot(GameOverReason.Death);
        Debug.Log($"[DemoEnding] 体験版終了につきセーブを削除しました。slot={slot} 成否={wiped}");
    }

    IEnumerator CoRun()
    {
        EnsureCanvas();
        ApplyClearTimeLabel();
#if DIMAZE_TGS
        ApplyTgsRecordLabels();
#endif
        _canvas.gameObject.SetActive(true);
        SetFadeAlpha(0f);
        _panelGroup.alpha = 0f;
        _panelGroup.blocksRaycasts = false;
        _panelGroup.interactable = false;

        // A. ボスを見せる時間。ここを詰めると「何か出た」で終わってしまう。
        yield return WaitUnscaled(revealHoldSeconds);

        // B. 暗転
        yield return CoFade(0f, 1f, fadeOutSeconds);

        // C. 案内を出す
        _panelGroup.gameObject.SetActive(true);
        yield return CoPanelFade(0f, 1f, panelFadeInSeconds);

#if DIMAZE_TGS
        // D. TGS 版はここで待たない。ボタンが無いので押させるものが無く、
        //    読む時間だけ取ってから自分でタイトルへ戻る。
        //    次の客が座った時点で必ずタイトル画面になっているのが目的。
        yield return WaitUnscaled(tgsAutoReturnSeconds);
        OnToTitlePressed();
#else
        yield return WaitUnscaled(inputLockSeconds);

        _panelGroup.blocksRaycasts = true;
        _panelGroup.interactable = true;
        SelectDefaultButton();
#endif
    }

#if !DIMAZE_TGS
    /// <summary>
    /// 既定の選択はウィッシュリスト側。パッドで開いたとき最初に当たる場所に置く。
    /// ここは体験版を最後まで遊んだ人だけが見る画面なので、死亡画面と違って誘導を主役にする。
    /// ボタンを出さない構成（製品版）では「タイトルへ」。
    /// </summary>
    void SelectDefaultButton()
    {
        Button target = _wishlistButton != null ? _wishlistButton : _toTitleButton;
        if (EventSystem.current == null || target == null)
            return;

        EventSystem.current.SetSelectedGameObject(null);
        EventSystem.current.SetSelectedGameObject(target.gameObject);

        if (_wishlistButton != null)
            WishlistPrompt.NotifyShown(WishlistPrompt.PlacementClear);
    }

    void OnWishlistPressed()
    {
        if (_leaving)
            return;

        WishlistPrompt.Open(WishlistPrompt.PlacementClear);
    }
#endif

    void OnToTitlePressed()
    {
        if (_leaving)
            return;
        _leaving = true;

        // 暗幕だけを次シーンへ持ち越す。
        // TearDown は Update 後・描画前に走り、実際のシーン読み込みは次フレームなので、
        // そのままだと暗幕が先に消えてダンジョンが 1 フレーム見えてしまう。
        DetachBlackoutForSceneLoad();

        // 止めた世界を戻してからでないと、遷移先も止まったまま始まる。
        Time.timeScale = 1f;
        UiPanelStack.Pop(UiPanelStack.Layer.GameOver);
        IsPlaying = false;

        // SceneManager.LoadScene を直接呼んではいけない。
        // タイトルへの遷移は PersistentAppRoot（HUD キャンバス等の常駐物）ごと
        // 畳む必要があり、その後始末は LoadTitleSceneAfterGameOver の中の
        // SceneFlowCoordinator / PersistentSceneLoadFlow.TearDownAllGameplayHosts が担っている。
        // 直接読み込むと常駐物が生き残り、タイトル画面にダンジョンの HUD が残る。
        GameSessionState.LoadTitleSceneAfterGameOver(titleSceneName);
    }

    /// <summary>
    /// 暗幕だけを親から切り離して次シーンへ持ち越す。
    /// <see cref="GameOverSequenceController"/> と同じ手口で、
    /// 常駐物の破棄と実際のシーン読み込みが 1 フレームずれる問題を吸収する。
    /// </summary>
    void DetachBlackoutForSceneLoad()
    {
        if (_canvas == null)
            return;

        SetFadeAlpha(1f);

        // パネルは持ち越さない。暗幕だけ残す。
        if (_panelGroup != null)
            _panelGroup.gameObject.SetActive(false);

        GameObject canvasGo = _canvas.gameObject;
        canvasGo.transform.SetParent(null, false);
        DontDestroyOnLoad(canvasGo);
        canvasGo.AddComponent<GameOverBlackoutHold>();

        // 以降このコントローラは Canvas を触らない。
        _canvas = null;
        _view = null;
    }

    /// <summary>
    /// 焼き付けたクリア時間をラベルへ流し込む。
    /// 書式が空、またはスロット無しで計測できなかった場合は行ごと消す
    /// （「クリア時間 0:00」はプレイヤーには不具合にしか見えない）。
    /// </summary>
    void ApplyClearTimeLabel()
    {
        if (_clearTimeLabel == null)
            return;

        bool show = !string.IsNullOrWhiteSpace(clearTimeFormat) && _clearTimeSeconds > 0f;
        _clearTimeLabel.gameObject.SetActive(show);
        if (!show)
            return;

        _clearTimeLabel.text = string.Format(
            GameStrings.ResolveLabel(clearTimeFormat), SceneLoadStatsFormatter.FormatPlayTime(_clearTimeSeconds));
    }

#if DIMAZE_TGS
    /// <summary>
    /// 稼いだゴールドと本日のベストを流し込む。
    /// ベストは「更新した」ならその一言だけ、していなければ今日の最速を出す。
    /// 並んでいる次の客に「この人より速く」と思わせるための行（§8-3 の貼り紙と同じ役割）。
    /// </summary>
    void ApplyTgsRecordLabels()
    {
        if (_goldLabel != null)
        {
            bool showGold = !string.IsNullOrWhiteSpace(tgsGoldFormat);
            _goldLabel.gameObject.SetActive(showGold);
            if (showGold)
                _goldLabel.text = string.Format(tgsGoldFormat, _earnedGold);
        }

        if (_bestLabel != null)
        {
            // 計測できていない（スロット無しのデバッグ起動）なら出さない。0:00 は不具合にしか見えない。
            bool measured = _clearTimeSeconds > 0f;
            if (!measured)
            {
                _bestLabel.gameObject.SetActive(false);
            }
            else if (_isNewBest)
            {
                _bestLabel.gameObject.SetActive(true);
                _bestLabel.text = GameStrings.ResolveLabel(tgsNewBestText);
                _bestLabel.color = Brass;
            }
            else
            {
                bool hasBest = _previousBestSeconds > 0f && !string.IsNullOrWhiteSpace(tgsBestFormat);
                _bestLabel.gameObject.SetActive(hasBest);
                if (hasBest)
                    _bestLabel.text = string.Format(
                        tgsBestFormat, SceneLoadStatsFormatter.FormatPlayTime(_previousBestSeconds));
            }
        }
    }

    /// <summary>QR の段。画像が無ければ何も作らない（空の枠を出さない）。</summary>
    void BuildTgsQr(Transform parent)
    {
        if (string.IsNullOrWhiteSpace(tgsQrResourcePath))
            return;

        Texture2D qr = Resources.Load<Texture2D>(tgsQrResourcePath);
        if (qr == null)
        {
            Debug.LogWarning($"[DemoEnding] QR 画像 Resources/{tgsQrResourcePath} が見つかりません。QR の段を出しません。", this);
            return;
        }

        var block = new GameObject("QrBlock");
        block.transform.SetParent(parent, false);
        block.AddComponent<RectTransform>();
        var blockLayout = block.AddComponent<VerticalLayoutGroup>();
        blockLayout.childAlignment = TextAnchor.MiddleCenter;
        blockLayout.childControlWidth = true;
        blockLayout.childControlHeight = true;
        blockLayout.childForceExpandWidth = false;
        blockLayout.childForceExpandHeight = false;
        blockLayout.spacing = 10f;
        blockLayout.padding = new RectOffset(0, 0, 18, 0);

        var imageGo = new GameObject("Qr");
        imageGo.transform.SetParent(block.transform, false);
        imageGo.AddComponent<RectTransform>();
        var image = imageGo.AddComponent<RawImage>();
        image.texture = qr;
        image.raycastTarget = false;
        var imageLayout = imageGo.AddComponent<LayoutElement>();
        imageLayout.preferredWidth = tgsQrSize;
        imageLayout.preferredHeight = tgsQrSize;

        TextMeshProUGUI caption = GameOverCanvasView.CreateText(block.transform, "QrCaption", tgsQrCaption, 24f, FontStyles.Normal);
        caption.color = new Color(0.62f, 0.60f, 0.56f, 1f);
        caption.alignment = TextAlignmentOptions.Center;
    }
#endif

    // ------------------------------------------------------------ 演出

    IEnumerator CoFade(float from, float to, float duration)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            SetFadeAlpha(Mathf.Lerp(from, to, Mathf.Clamp01(t / duration)));
            yield return null;
        }

        SetFadeAlpha(to);
    }

    IEnumerator CoPanelFade(float from, float to, float duration)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            _panelGroup.alpha = Mathf.Lerp(from, to, Mathf.Clamp01(t / duration));
            yield return null;
        }

        _panelGroup.alpha = to;
    }

    void SetFadeAlpha(float alpha)
    {
        if (_fadeImage == null)
            return;

        Color c = _fadeImage.color;
        c.a = Mathf.Clamp01(alpha);
        _fadeImage.color = c;
    }

    static IEnumerator WaitUnscaled(float seconds)
    {
        if (seconds <= 0f)
            yield break;

        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    // ------------------------------------------------------------ UI（見た目はプレハブ DemoEndingCanvasView）

    /// <summary>
    /// 画面を用意する。見た目はプレハブ UI/Resources/RuntimeUi/DemoEndingCanvasView.prefab。
    /// 文言（見出し・本文・ボタン）はこのクラスの Inspector の値を毎回流し込む。
    /// </summary>
    void EnsureCanvas()
    {
        if (_canvas != null)
            return;

        DemoEndingCanvasView view = BakedUiPrefab.Spawn<DemoEndingCanvasView>(transform);
        if (view == null)
        {
            var go = new GameObject(nameof(DemoEndingCanvasView));
            go.transform.SetParent(transform, false);
            view = go.AddComponent<DemoEndingCanvasView>();
            view.BakeLayout();
        }

        view.gameObject.name = "DemoEndingCanvas";

        _view = view;
        _canvas = view.canvas;
        _fadeImage = view.fadeImage;
        _panelGroup = view.panelGroup;
        _clearTimeLabel = view.clearTimeLabel;

        view.header.text = GameStrings.ResolveLabel(headerText);
        view.body.text = GameStrings.ResolveLabel(bodyText);

#if DIMAZE_TGS
        // TGS 版はボタンを一切出さない。
        // 「押さないと進まないもの」を画面に残さないことがそのまま無人運用になる。
        view.buttonsRoot.SetActive(false);
        BuildTgsBlock(view.tgsSlot);
#else
        view.toTitleLabel.text = GameStrings.ResolveLabel(toTitleLabel);
        view.toTitleButton.onClick.AddListener(OnToTitlePressed);
        _toTitleButton = view.toTitleButton;

        bool wishlist = WishlistPrompt.IsAvailable;
        view.wishlistButton.gameObject.SetActive(wishlist);
        if (wishlist)
        {
            view.wishlistLabel.text = WishlistPrompt.ButtonLabel;
            view.wishlistButton.onClick.AddListener(OnWishlistPressed);
            _wishlistButton = view.wishlistButton;
        }
#endif

        view.gameObject.SetActive(false);
    }

#if DIMAZE_TGS
    /// <summary>
    /// TGS 版だけの記録・告知・QR。プレハブの枠（TgsBlock）に足して出す
    /// （焼くときのビルド設定が違うので、プレハブには入れていない）。
    /// </summary>
    void BuildTgsBlock(RectTransform slot)
    {
        if (slot == null || slot.childCount > 0)
            return;

        slot.gameObject.SetActive(true);

        _goldLabel = GameOverCanvasView.CreateText(slot, "EarnedGold", string.Empty, 28f, FontStyles.Normal);
        _goldLabel.color = Brass;
        _goldLabel.alignment = TextAlignmentOptions.Center;

        _bestLabel = GameOverCanvasView.CreateText(slot, "TodayBest", string.Empty, 26f, FontStyles.Normal);
        _bestLabel.color = new Color(0.62f, 0.60f, 0.56f, 1f);
        _bestLabel.alignment = TextAlignmentOptions.Center;

        // 告知は記録（タイム・ゴールド・ベスト）と QR のあいだ。記録を読み終えた目がそのまま QR へ降りる位置。
        if (!string.IsNullOrWhiteSpace(tgsNextFestText))
        {
            _nextFestLabel = GameOverCanvasView.CreateText(slot, "NextFest", tgsNextFestText, tgsNextFestFontSize, FontStyles.Bold);
            _nextFestLabel.color = new Color(0.96f, 0.94f, 0.90f, 1f);
            _nextFestLabel.alignment = TextAlignmentOptions.Center;
            var nextFestLayout = _nextFestLabel.gameObject.AddComponent<LayoutElement>();
            nextFestLayout.minHeight = tgsNextFestFontSize * 1.9f;   // 上下に一呼吸ぶんの余白
        }

        BuildTgsQr(slot);
    }
#endif
}
