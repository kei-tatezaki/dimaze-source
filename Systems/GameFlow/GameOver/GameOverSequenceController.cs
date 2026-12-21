using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 死亡時のゲームオーバー演出（YOU DIED → リザルト）と、その後のシーン遷移を統括する。
///
/// <para>
/// フェーズ A: 死亡モーションのホールド／B: 暗転／C: YOU DIED／D: リザルトと入力待ち。
/// すべて <c>Time.unscaledDeltaTime</c> 基準で、<c>WorldSimulationPause</c> や
/// <c>CombatHitStop</c> が timeScale を触っていても尺が崩れない。
/// </para>
///
/// <para>
/// 見た目はプレハブ（<see cref="GameOverCanvasView"/>、UI/Resources/RuntimeUi/GameOverCanvasView.prefab）。
/// このクラスは尺・入力・遷移だけを持つ。Persistent 配下に置かれる想定。
/// </para>
/// </summary>
[DefaultExecutionOrder(-424)]
public class GameOverSequenceController : MonoBehaviour
{
    public static GameOverSequenceController Instance { get; private set; }

    /// <summary>ゲームオーバー演出中。他 UI やポーズの抑止に使う。</summary>
    public static bool IsPlaying { get; private set; }

    [Header("Timing (unscaled)")]
    [Tooltip("死亡モーションと、何にやられたのかを見せるための待ち。\n"
        + "ここを短くすると、殺された瞬間を見る前に画面が切り替わる。")]
    [SerializeField, Min(0f)] float deathHoldSeconds = 2.6f;
    [SerializeField, Min(0.05f)] float fadeOutSeconds = 0.85f;
    [SerializeField, Min(0.05f)] float youDiedFadeInSeconds = 0.6f;
    [SerializeField, Min(0f)] float youDiedHoldSeconds = 1.2f;
    [SerializeField, Min(0.05f)] float youDiedFadeOutSeconds = 0.6f;
    [Tooltip("YOU DIED をスキップ可能にするまでの待ち。")]
    [SerializeField, Min(0f)] float youDiedSkipEnableDelay = 0.8f;
    [SerializeField, Min(0.05f)] float resultFadeInSeconds = 0.45f;

    [Header("暗幕の濃さ")]
    [Tooltip("YOU DIED を出している間の暗幕の濃さ。\n"
        + "1 にすると真っ暗で、何にやられたのか確かめられなくなる。")]
    [SerializeField, Range(0f, 1f)] float worldDimAlpha = 0.55f;
    [Tooltip("リザルトを出している間の暗幕の濃さ。文字が読める範囲で、できるだけ背景を残す。")]
    [SerializeField, Range(0f, 1f)] float resultDimAlpha = 0.78f;
    [Tooltip("YOU DIED の濃さからリザルトの濃さへ移るのにかける秒数。")]
    [SerializeField, Min(0.05f)] float resultDimFadeSeconds = 0.5f;
    [Tooltip("リザルト表示直後の誤爆防止。この間ボタンを押せない。")]
    [SerializeField, Min(0f)] float resultInputLockSeconds = 0.4f;

    [Header("Scene")]
    [SerializeField] string titleSceneName = TitleSceneIntent.TitleScene;

#if DIMAZE_TGS
    [Header("TGS 版 — Next Fest の告知（クリア画面 DemoEndingSequenceController と同じ文言にすること）")]
    [Tooltip("空にすると告知の段ごと出さない。\n"
        + "Steam Next Fest 2026年10月版は 10/19 10:00 PDT 〜 10/26 10:00 PDT ＝ 日本時間 10/20(火) 2:00 〜 10/27(火) 2:00。")]
    [SerializeField] string tgsNextFestText = "10月20日から Steam Next Fest で体験版を配信！";
    [SerializeField, Min(10f)] float tgsNextFestFontSize = 30f;
    [Tooltip("Resources 配下の QR 画像（拡張子なし）。見つからなければ QR だけ出さない。")]
    [SerializeField] string tgsQrResourcePath = "TgsStoreQr";
    [SerializeField] string tgsQrCaption = "Steam ページ（ウィッシュリスト）はこちら";
    [SerializeField, Min(64f)] float tgsQrSize = 180f;
#endif

    /// <summary>
    /// Canvas.sortingOrder は short 上限（32767）で丸められる。自前カーソル（CustomUiCursor）が
    /// 32767 を使っているので、その直下に潜り込ませてカーソルだけは常に手前に描かせる。
    /// </summary>
    const int CanvasSortingOrder = 32760;

    GameOverCanvasView _view;
    Canvas _canvas;
    Image _fadeImage;
    CanvasGroup _youDiedGroup;
    RectTransform _youDiedLabelRect;
    TextMeshProUGUI _skipHint;
    CanvasGroup _resultGroup;
    TextMeshProUGUI _causeLine;
    GameObject _depthRow;
    TextMeshProUGUI _depthValue;
    TextMeshProUGUI _timeValue;
    Button _toTitleButton;

    /// <summary>EASY のときだけ出す「やり直す」。HARD では null。</summary>
    Button _retryButton;

    /// <summary>体験版 (Steam) だけ出す。それ以外の構成では null。</summary>
    Button _wishlistButton;

    /// <summary>
    /// 死んだスロットが HARD（セーブごと消える）か。<see cref="Play"/> の時点で読んで固定する。
    /// EASY は消さずに、最後に層・拠点に入ったときの保存から「やり直す」。
    /// </summary>
    bool _permadeath = true;

    RunResultSnapshot _snapshot;
    bool _running;
    bool _choiceMade;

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

        // 演出の途中で破棄されると CoRun が止まり、FinishAndLeave の Pop に到達しない。
        // GameOver レイヤーが積まれたままだと PlayerInputModeState がずっとメニュー扱いになり、
        // 次のプレイの開始直後から一切操作できなくなる。
        if (_running)
        {
            _running = false;
            UiPanelStack.Pop(UiPanelStack.Layer.GameOver);
        }
    }

    public static GameOverSequenceController EnsureExists(Transform parent = null)
    {
        if (Instance != null)
            return Instance;

        GameOverSequenceController existing = FindFirstObjectByType<GameOverSequenceController>(FindObjectsInactive.Include);
        if (existing != null)
        {
            // 非アクティブのまま返すと Awake 未実行で StartCoroutine に失敗する。
            if (!existing.gameObject.activeSelf)
                existing.gameObject.SetActive(true);

            Instance = existing;
            return existing;
        }

        var go = new GameObject(nameof(GameOverSequenceController));
        if (parent != null)
            go.transform.SetParent(parent, false);

        return go.AddComponent<GameOverSequenceController>();
    }

    /// <summary>
    /// ゲームオーバー演出を開始する。多重呼び出しは無視される。
    /// <paramref name="snapshot"/> は <c>WipeActiveSlot</c> より前に取得したものであること。
    /// </summary>
    public void Play(RunResultSnapshot snapshot, string titleSceneNameOverride = null)
    {
        if (_running)
            return;

        if (!string.IsNullOrWhiteSpace(titleSceneNameOverride))
            titleSceneName = titleSceneNameOverride.Trim();

        _running = true;
        IsPlaying = true;
        _choiceMade = false;
        _snapshot = snapshot;
        // 2026-10-14: 難易度を一本化。死んでもセーブは消えず、装備だけ持って 1 層から起き上がる。
        // 画面は「倒れた」＋「起き上がる」（旧 EASY の見た目）を使う。
        _permadeath = false;
        _retryButton = null;

        UiPanelStack.TryPush(UiPanelStack.Layer.GameOver);
        StartCoroutine(CoRun());
    }

    IEnumerator CoRun()
    {
        EnsureCanvas();
        ApplyModeToUi();
        _canvas.gameObject.SetActive(true);
        SetFadeAlpha(0f);
        _youDiedGroup.alpha = 0f;
        _resultGroup.alpha = 0f;
        _resultGroup.blocksRaycasts = false;
        _resultGroup.interactable = false;

        // A. 死亡モーションを見せる。
        //    ここは暗幕 0 のまま。世界も止めていないので、
        //    自分を殺した相手がまだそこで動いているのが見える。
        yield return WaitUnscaled(deathHoldSeconds);

        // B. 暗転。ただし真っ暗にはしない。
        //    背景を透かしたまま YOU DIED を重ねて、何にやられたのかを読ませる。
        // 顔・体力・道具の列・地図などの HUD を消す（2026-11-14 体験版の点検: 暗幕の上で明るく残り、結果の字と重なって読みにくかった）。
        // 戻すのは次の場面の読み込み（PersistentAppRoot ごと作り直す）に任せる
        GameplayHudVisibility.HideImmediate();
        yield return CoFade(0f, worldDimAlpha, fadeOutSeconds);

        // C. YOU DIED
        yield return CoYouDied();

        // D. リザルト
        yield return CoResult();
    }

    IEnumerator CoYouDied()
    {
        _youDiedGroup.gameObject.SetActive(true);
        _skipHint.alpha = 0f;

        bool skipped = false;
        float elapsed = 0f;

        // フェーズ C 全体の経過。スキップ猶予はフェードイン / ホールドを跨いで判定する。
        float phaseElapsed = 0f;

        // フェードイン（わずかに縮みながら出る）
        while (elapsed < youDiedFadeInSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            phaseElapsed += Time.unscaledDeltaTime;

            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / youDiedFadeInSeconds));
            _youDiedGroup.alpha = t;
            float scale = Mathf.Lerp(1.06f, 1f, t);
            _youDiedLabelRect.localScale = new Vector3(scale, scale, 1f);

            if (phaseElapsed >= youDiedSkipEnableDelay && WasSkipPressed())
            {
                skipped = true;
                break;
            }

            yield return null;
        }

        if (!skipped)
        {
            _youDiedGroup.alpha = 1f;
            _youDiedLabelRect.localScale = Vector3.one;

            float held = 0f;
            while (held < youDiedHoldSeconds)
            {
                held += Time.unscaledDeltaTime;
                phaseElapsed += Time.unscaledDeltaTime;
                _skipHint.alpha = Mathf.Clamp01(held / 0.4f) * 0.55f;

                if (phaseElapsed >= youDiedSkipEnableDelay && WasSkipPressed())
                {
                    skipped = true;
                    break;
                }

                yield return null;
            }
        }

        // フェードアウト（スキップ時は短縮）
        float outDuration = skipped ? 0.18f : youDiedFadeOutSeconds;
        float startAlpha = _youDiedGroup.alpha;
        float t2 = 0f;
        while (t2 < outDuration)
        {
            t2 += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t2 / outDuration);
            _youDiedGroup.alpha = Mathf.Lerp(startAlpha, 0f, k);
            _skipHint.alpha = Mathf.Lerp(_skipHint.alpha, 0f, k);
            yield return null;
        }

        _youDiedGroup.alpha = 0f;
        _youDiedGroup.gameObject.SetActive(false);
    }

    IEnumerator CoResult()
    {
        ApplySnapshotToUi();

        _resultGroup.gameObject.SetActive(true);
        _resultGroup.blocksRaycasts = true;
        UiCursorPolicy.ApplyMenuCursor();
        UiEventSystemUtility.EnsureSingleEventSystem();

        // リザルトは字が多いので少しだけ濃くする。ここでも真っ暗にはしない。
        // 文字と一緒に背景を出しておくと、死因の一行が何を指しているのか目で確かめられる。
        StartCoroutine(CoFade(worldDimAlpha, resultDimAlpha, resultDimFadeSeconds));

        float t = 0f;
        while (t < resultFadeInSeconds)
        {
            t += Time.unscaledDeltaTime;
            _resultGroup.alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / resultFadeInSeconds));
            yield return null;
        }

        _resultGroup.alpha = 1f;

        // 誤爆防止のロック
        yield return WaitUnscaled(resultInputLockSeconds);

        _resultGroup.interactable = true;
        SelectDefaultButton();

        if (_wishlistButton != null)
            WishlistPrompt.NotifyShown(WishlistPrompt.PlacementDeath);
    }

    void ApplySnapshotToUi()
    {
        _causeLine.text = RunResultCollector.FormatCauseLine(_snapshot);

        bool hasDepth = _snapshot != null && _snapshot.HasDepthInfo;
        _depthRow.SetActive(hasDepth);
        if (hasDepth)
            _depthValue.text = RunResultCollector.FormatDepth(_snapshot);

        _timeValue.text = RunResultCollector.FormatElapsed(_snapshot);

        if (_view != null && _view.killsRow != null)
        {
            _view.killsRow.SetActive(LifeRunCounters.Enabled);
            _view.spellsRow.SetActive(LifeRunCounters.Enabled);
            _view.killsValue.text = LifeRunCounters.EnemiesDefeated.ToString();
            _view.spellsValue.text = LifeRunCounters.SpellsEaten.ToString();
        }
        // 残る物（通算の最深層・拠点に預けた素材）
        if (_view != null && _view.deepestRow != null)
        {
            int deepest = _snapshot != null ? _snapshot.LifetimeDeepestFloor : 0;
            _view.deepestRow.SetActive(deepest > 0);
            if (deepest > 0)
                _view.deepestValue.text = GameStrings.Format("dungeon.depth_label", deepest);
        }
        if (_view != null && _view.storedRow != null)
        {
            int stored = SanctumInventory.CountStoredMaterials();
            _view.storedRow.SetActive(stored > 0);
            if (stored > 0)
                _view.storedValue.text = stored.ToString();
        }
        LifeRunCounters.ResetForNewLife();   // 次の命は 0 から数える
    }

    void SelectDefaultButton()
    {
        Button target = _retryButton != null ? _retryButton : _toTitleButton;
        if (EventSystem.current == null || target == null)
            return;

        EventSystem.current.SetSelectedGameObject(target.gameObject);
    }

    // ---------------------------------------------------------------- 遷移

    void OnToTitlePressed()
    {
        if (_choiceMade)
            return;

        _choiceMade = true;
        FinishAndLeave(retry: false);
    }

    void OnRetryPressed()
    {
        if (_choiceMade)
            return;

        _choiceMade = true;
        FinishAndLeave(retry: true);
    }

    /// <summary>
    /// タイトルシーンへ。死亡後の行き先はここ一本に固定している。
    ///
    /// HARD … スロットを Wipe（セーブごと消える）。
    /// EASY … 消さない。ファイルには最後に層・拠点に入ったときの状態が残っているので、
    ///         「やり直す」ならタイトルを素通りしてそこから Continue、「タイトルへ」なら普通にタイトル。
    ///         どちらも、やめて再開したときと同じ状態（持ち物・スキル・所持金もその時点）に戻る。
    /// </summary>
    void FinishAndLeave(bool retry)
    {
        _resultGroup.interactable = false;
        _resultGroup.blocksRaycasts = false;
        _resultGroup.alpha = 0f;

        DetachBlackoutForSceneLoad();

        UiPanelStack.Pop(UiPanelStack.Layer.GameOver);
        IsPlaying = false;

        // どちらを押しても、ここでセーブを「装備だけ持って 1 層から」に作り直す。
        // 「起き上がる」はタイトルを素通りしてそのまま続き、「タイトルへ」は普通にタイトル（続きからも同じ状態）。
        GameSessionState session = GameSessionState.Instance;
        bool respawned = session != null && session.RespawnAfterDeathKeepingEquipment(RunResultCollector.FormatCauseLine(_snapshot));
        if (respawned && retry && session.ActiveSlotIndex >= 0)
            TitleSceneIntent.RequestAutoContinue(session.ActiveSlotIndex);

        GameSessionState.LoadTitleSceneAfterGameOver(titleSceneName);
    }

    /// <summary>
    /// 暗幕だけを親から切り離して次シーンへ持ち越す。
    ///
    /// <para>
    /// タイトルへの遷移は <c>PersistentSceneLoadFlow.TearDownAllGameplayHosts()</c> が
    /// PersistentAppRoot ごと <c>Destroy</c> する。Unity の Destroy は「Update 後・描画前」に走り、
    /// 実際の <c>LoadScene</c> は次フレームなので、そのままだと暗幕だけ先に消えて
    /// 死体の転がったダンジョンが 1 フレーム見えてしまう。
    /// </para>
    /// </summary>
    void DetachBlackoutForSceneLoad()
    {
        if (_canvas == null)
            return;

        SetFadeAlpha(1f);

        GameObject canvasGo = _canvas.gameObject;
        canvasGo.transform.SetParent(null, false);
        DontDestroyOnLoad(canvasGo);
        canvasGo.AddComponent<GameOverBlackoutHold>();

        // 以降このコントローラは Canvas を触らない。
        _canvas = null;
        _view = null;
    }

    // ---------------------------------------------------------------- 入力

    static bool WasSkipPressed()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.anyKey.wasPressedThisFrame)
            return true;

        Mouse mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            return true;

        Gamepad pad = Gamepad.current;
        if (pad != null
            && (pad.buttonSouth.wasPressedThisFrame
                || pad.buttonEast.wasPressedThisFrame
                || pad.startButton.wasPressedThisFrame))
        {
            return true;
        }

        return false;
    }

    // ---------------------------------------------------------------- 補助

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

    void SetFadeAlpha(float alpha)
    {
        if (_fadeImage == null)
            return;

        Color c = _fadeImage.color;
        c.a = Mathf.Clamp01(alpha);
        _fadeImage.color = c;
    }

    // ---------------------------------------------------------------- UI（見た目はプレハブ GameOverCanvasView）

    /// <summary>
    /// 画面を用意する。見た目はプレハブ UI/Resources/RuntimeUi/GameOverCanvasView.prefab。
    /// タイトルへ戻るときに Canvas ごと切り離して持ち越すので、次に死んだときはまた新しく出す。
    /// </summary>
    void EnsureCanvas()
    {
        if (_canvas != null)
            return;

        GameOverCanvasView view = BakedUiPrefab.Spawn<GameOverCanvasView>(transform);
        if (view == null)
        {
            var go = new GameObject(nameof(GameOverCanvasView));
            go.transform.SetParent(transform, false);
            view = go.AddComponent<GameOverCanvasView>();
            view.BakeLayout();
        }

        view.gameObject.name = "GameOverCanvas";

        view.EnsureExtraRows();
        _view = view;
        _canvas = view.canvas;
        _fadeImage = view.fadeImage;
        _youDiedGroup = view.youDiedGroup;
        _youDiedLabelRect = view.youDiedLabel.rectTransform;
        _skipHint = view.skipHint;
        _resultGroup = view.resultGroup;
        _causeLine = view.causeLine;
        _depthRow = view.depthRow;
        _depthValue = view.depthValue;
        _timeValue = view.timeValue;
        _toTitleButton = view.toTitleButton;

        // 押したときの処理はプレハブに保存できないので、ここでつなぐ。
        view.retryButton.onClick.AddListener(OnRetryPressed);
        view.toTitleButton.onClick.AddListener(OnToTitlePressed);
        view.wishlistButton.onClick.AddListener(OnWishlistPressed);

#if DIMAZE_TGS
        // 死んで終わった客にも告知を出す。倒れた直後は熱が一番高い瞬間なので、ここを逃さない。
        BuildTgsNotice(view.tgsSlot);
#endif

        view.gameObject.SetActive(false);
    }

    /// <summary>
    /// HARD / EASY と体験版かどうかで、出す部品と文言を切り替える。表示のたびに呼ぶ。
    /// EASY だけ「やり直す」（初期フォーカスもこちら）。体験版だけウィッシュリストの段。
    /// </summary>
    void ApplyModeToUi()
    {
        if (_view == null)
            return;

        _view.ApplyStrings(_permadeath);

        _view.retryButton.gameObject.SetActive(!_permadeath);
        _retryButton = _permadeath ? null : _view.retryButton;

        bool wishlist = WishlistPrompt.IsAvailable;
        _view.wishlistBlock.SetActive(wishlist);
        _wishlistButton = wishlist ? _view.wishlistButton : null;
    }

    void OnWishlistPressed()
    {
        // シーンは動かさない。ストアを閉じて戻ってきたら、そのまま「タイトルへ」を押せる。
        if (_choiceMade)
            return;

        WishlistPrompt.Open(WishlistPrompt.PlacementDeath);
    }

#if DIMAZE_TGS
    /// <summary>
    /// Next Fest の告知と QR。プレハブの枠（TgsNotice）に足して出す。
    /// TGS 版だけの部品なので、プレハブには入れていない（焼くときのビルド設定が違うため）。
    /// </summary>
    void BuildTgsNotice(RectTransform slot)
    {
        if (slot == null || slot.childCount > 0)
            return;

        bool hasText = !string.IsNullOrWhiteSpace(tgsNextFestText);
        Texture2D qr = string.IsNullOrWhiteSpace(tgsQrResourcePath) ? null : Resources.Load<Texture2D>(tgsQrResourcePath);
        if (!hasText && qr == null)
            return;

        slot.gameObject.SetActive(true);

        if (hasText)
        {
            TextMeshProUGUI notice = GameOverCanvasView.CreateText(slot, "NextFest", tgsNextFestText, tgsNextFestFontSize, FontStyles.Bold);
            notice.color = new Color(0.94f, 0.92f, 0.90f, 1f);
            notice.alignment = TextAlignmentOptions.Center;
            GameOverCanvasView.AddPreferredHeight(notice.gameObject, tgsNextFestFontSize * 1.5f);
        }

        if (qr == null)
        {
            Debug.LogWarning($"[GameOver] QR 画像 Resources/{tgsQrResourcePath} が見つかりません。QR を出しません。", this);
            return;
        }

        var imageGo = new GameObject("Qr");
        imageGo.transform.SetParent(slot, false);
        imageGo.AddComponent<RectTransform>();
        var image = imageGo.AddComponent<RawImage>();
        image.texture = qr;
        image.raycastTarget = false;
        var imageLayout = imageGo.AddComponent<LayoutElement>();
        imageLayout.preferredWidth = tgsQrSize;
        imageLayout.preferredHeight = tgsQrSize;
        imageLayout.minWidth = tgsQrSize;
        imageLayout.minHeight = tgsQrSize;

        TextMeshProUGUI caption = GameOverCanvasView.CreateText(slot, "QrCaption", tgsQrCaption, 22f, FontStyles.Normal);
        caption.color = new Color(0.62f, 0.60f, 0.58f, 1f);
        caption.alignment = TextAlignmentOptions.Center;
        GameOverCanvasView.AddPreferredHeight(caption.gameObject, 30f);
    }
#endif
}

/// <summary>
/// ゲームオーバー遷移中の暗幕を次シーンまで持ち越し、到着後に明転して自壊する。
/// <see cref="GameOverSequenceController.DetachBlackoutForSceneLoad"/> から付与される。
/// </summary>
public class GameOverBlackoutHold : MonoBehaviour
{
    [SerializeField, Min(0.05f)] float fadeInSeconds = 0.5f;

    /// <summary>シーンが読み込まれないまま残り続けないための保険。</summary>
    const float SafetyTimeoutSeconds = 20f;

    bool _sceneArrived;

    void OnEnable() => UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;

    void OnDisable() => UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;

    void Start() => StartCoroutine(CoHoldThenFade());

    void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (mode == UnityEngine.SceneManagement.LoadSceneMode.Single)
            _sceneArrived = true;
    }

    IEnumerator CoHoldThenFade()
    {
        float waited = 0f;
        while (!_sceneArrived && waited < SafetyTimeoutSeconds)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }

        // 到着直後は次シーン側の初期化（ロードオーバーレイの表示など）を 1 フレーム待つ。
        yield return null;

        var image = GetComponentInChildren<Image>(true);
        if (image != null)
        {
            float t = 0f;
            while (t < fadeInSeconds)
            {
                t += Time.unscaledDeltaTime;
                Color c = image.color;
                c.a = Mathf.Lerp(1f, 0f, Mathf.Clamp01(t / fadeInSeconds));
                image.color = c;
                yield return null;
            }
        }

        Destroy(gameObject);
    }
}
