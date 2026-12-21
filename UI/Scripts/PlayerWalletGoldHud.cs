using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 所持金を画面上部中央に表示する。
/// ShopScene では常時表示、DungeonScene では入手した瞬間だけ表示して数秒後にフェードアウトする。
/// 増分は CoinGainChip が到着するまで表示を保留し、到着時にカウントアップ演出で反映する。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerWalletGoldHud : MonoBehaviour
{
    const float HubFontSize = 40f;
    const string DungeonSceneName = "DungeonScene";

    /// <summary>チップが届かないまま放置された増分を強制反映するまでの猶予。</summary>
    const float WithheldGainTimeout = 2.5f;

    static PlayerWalletGoldHud _instance;

    [SerializeField] TextMeshProUGUI walletLabel;

    [Header("ダンジョンでの一時表示")]
    [SerializeField, Min(0.1f)] float dungeonHoldSeconds = 3f;
    [SerializeField, Min(0.05f)] float dungeonFadeSeconds = 0.5f;

    [Header("加算アニメーション")]
    [Tooltip("カウントアップにかける時間の目安（秒）。")]
    [SerializeField, Min(0.05f)] float countUpSeconds = 0.3f;
    [SerializeField, Min(0f)] float punchScale = 0.28f;
    [SerializeField, Min(0.05f)] float punchSeconds = 0.22f;
    [SerializeField] Color gainFlashColor = Color.white;

    /// <summary>
    /// 所持金の色。**真鍮**（設計 Docs/Hub_ShopScene_Design.md §4-3「真鍮＝触れる」）。
    /// 拠点で買う・売る・強化するの判断材料になる数字なので、取引の色に揃える。
    /// 以前は水色 (0.62, 0.9, 1) のハードコードで、拠点の語彙と繋がっていなかった。
    /// </summary>
    [SerializeField] Color _baseColor = new(0.83f, 0.66f, 0.36f, 1f);

    [Tooltip("数字の左に置くコイン印。空でもよい。色は所持金と同じ真鍮に揃える。")]
    [SerializeField] UnityEngine.UI.Image coinMark;

    /// <summary>
    /// 数字を等幅で描く。**カウントアップ中の微振動を止めるためのもの。**
    ///
    /// <para>
    /// 通常のプロポーショナル字形だと 1 と 8 で送り幅が違うので、
    /// カウントアップで桁が回るあいだ字面の幅が毎フレーム変わり、文字列全体が細かく揺れる。
    /// 読み手には「何かが動いた」という信号だけが残って、肝心の額は読めない。
    /// </para>
    ///
    /// <para>
    /// 等幅にするのは<b>数字だけ</b>。桁区切りのカンマや小数点まで数字幅にすると
    /// 「1,250」の区切りの前後がだぶついて読みにくくなる。
    /// </para>
    /// </summary>
    [Tooltip("数字だけを等幅で描く。カウントアップ中に字幅差で表示が揺れるのを止める。")]
    [SerializeField] bool monospaceDigits = true;

    string _lastText = string.Empty;

    /// <summary>'0' の送り幅（em）。フォントから引く。0 以下なら等幅化しない。</summary>
    float _digitEm;
    bool _digitEmReady;

    StringBuilder _textBuilder;
    CanvasGroup _canvasGroup;
    RectTransform _labelRect;

    bool _dungeonBaselineReady;
    float _dungeonLastGold;
    float _dungeonHideAt;

    float _shownGold;
    bool _shownGoldReady;
    int _withheldGain;
    float _withheldSince;
    float _punchElapsed = Mathf.Infinity;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void HandleAfterSceneLoad()
    {
        SceneManager.sceneLoaded += HandleSceneLoaded;
        RefreshIfPresent();
    }

    static void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => RefreshIfPresent();

    static void RefreshIfPresent()
    {
        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return;

        PlayerWalletGoldHud hud = canvasRoot.GetComponentInChildren<PlayerWalletGoldHud>(true);
        if (hud == null)
            return;

        if (ShouldShowInScene(SceneManager.GetActiveScene()))
            hud.ForceRefresh();
        else
            hud.HideForUnsupportedScene();
    }

    void Awake()
    {
        _instance = this;

        if (walletLabel == null)
            walletLabel = GetComponentInChildren<TextMeshProUGUI>(true);
        if (walletLabel != null)
            _labelRect = walletLabel.rectTransform;

        _canvasGroup = GetComponent<CanvasGroup>();
        if (_canvasGroup == null)
            _canvasGroup = gameObject.AddComponent<CanvasGroup>();
        _canvasGroup.interactable = false;
        _canvasGroup.blocksRaycasts = false;

        ApplyPresentation();
    }

    void OnEnable()
    {
        _instance = this;
        GameSettings.LanguageChanged += HandleLanguageChanged;
        CoinGainEvents.GoldGained += HandleGoldGained;
        ResetDungeonBaseline();
        RefreshUi();
    }

    void OnDisable()
    {
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        CoinGainEvents.GoldGained -= HandleGoldGained;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    // ----------------------------------------------------------------- 増分の保留と反映

    /// <summary>取得の瞬間。金額は既に加算済みだが、チップが届くまで表示には出さない。</summary>
    void HandleGoldGained(int amount)
    {
        if (amount <= 0)
            return;

        _withheldGain += amount;
        _withheldSince = Time.unscaledTime;

        // 飛んでくる先が見えていないと演出が成立しないので、この時点で HUD を出す。
        ExtendDungeonVisibility();
    }

    /// <summary>チップがHUDへ到着した。ここで初めて表示値へ反映する。</summary>
    public static void ReceiveGain(int amount)
    {
        if (_instance != null)
            _instance.ApplyGain(amount);
    }

    void ApplyGain(int amount)
    {
        if (amount <= 0)
            return;

        _withheldGain = Mathf.Max(0, _withheldGain - amount);
        _punchElapsed = 0f;
        ExtendDungeonVisibility();
    }

    void ExtendDungeonVisibility() =>
        _dungeonHideAt = Time.unscaledTime + dungeonHoldSeconds + dungeonFadeSeconds;

    // ----------------------------------------------------------------- 外部参照用

    /// <summary>チップの飛翔先。HUD の中心をスクリーン座標で返す。</summary>
    public static bool TryGetScreenPosition(out Vector2 screenPosition)
    {
        screenPosition = default;
        if (_instance == null || !_instance.isActiveAndEnabled)
            return false;

        if (_instance.transform is not RectTransform rect)
            return false;

        Canvas canvas = _instance.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.rootCanvas != null
            && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.rootCanvas.worldCamera
            : null;

        Vector3 worldCenter = rect.TransformPoint(rect.rect.center);
        screenPosition = RectTransformUtility.WorldToScreenPoint(cam, worldCenter);
        return true;
    }

    /// <summary>チップの字面を HUD に揃えるためのフォント。</summary>
    public static TMP_FontAsset ResolveLabelFont() =>
        _instance != null && _instance.walletLabel != null ? _instance.walletLabel.font : null;

    // ----------------------------------------------------------------- ループ

    void LateUpdate()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!ShouldShowInScene(scene))
        {
            HideForUnsupportedScene();
            return;
        }

        TickWithheldTimeout();
        TickCountUp();
        TickPunch();
        RefreshUi();
        TickVisibility(scene);
        EnsureDrawOrder();
    }

    /// <summary>チップが失われた場合でも所持金が表示に出ないままにならないようにする。</summary>
    void TickWithheldTimeout()
    {
        if (_withheldGain <= 0)
            return;

        if (Time.unscaledTime - _withheldSince >= WithheldGainTimeout)
            _withheldGain = 0;
    }

    /// <summary>表示値を「実所持金 - 保留中の増分」へ滑らかに寄せる。</summary>
    void TickCountUp()
    {
        float target = Mathf.Max(0f, ResolveOwnedGold() - _withheldGain);

        if (!_shownGoldReady)
        {
            _shownGoldReady = true;
            _shownGold = target;
            return;
        }

        float diff = target - _shownGold;
        if (Mathf.Abs(diff) < 0.51f)
        {
            _shownGold = target;
            return;
        }

        // 差分に比例した速度なので、大量取得ほど速く回る。
        float rate = Mathf.Abs(diff) / Mathf.Max(0.05f, countUpSeconds);
        rate = Mathf.Max(rate, 12f);
        _shownGold = Mathf.MoveTowards(_shownGold, target, rate * Time.unscaledDeltaTime);
    }

    /// <summary>到着時のパンチスケール＋色フラッシュ。</summary>
    void TickPunch()
    {
        if (walletLabel == null)
            return;

        float duration = Mathf.Max(0.05f, punchSeconds);
        if (_punchElapsed >= duration)
        {
            if (_labelRect != null && _labelRect.localScale != Vector3.one)
                _labelRect.localScale = Vector3.one;
            if (walletLabel.color != _baseColor)
                walletLabel.color = _baseColor;
            return;
        }

        _punchElapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(_punchElapsed / duration);
        float curve = Mathf.Sin(t * Mathf.PI);

        if (_labelRect != null)
            _labelRect.localScale = Vector3.one * (1f + punchScale * curve);
        walletLabel.color = Color.Lerp(_baseColor, gainFlashColor, curve);
    }

    /// <summary>ShopScene は常時不透明、DungeonScene は入手時のみ表示して時間経過でフェードアウト。</summary>
    void TickVisibility(Scene scene)
    {
        if (_canvasGroup == null)
            return;

        if (!IsDungeonScene(scene))
        {
            _dungeonBaselineReady = false;
            _canvasGroup.alpha = 1f;
            return;
        }

        float gold = ResolveOwnedGold();

        if (!_dungeonBaselineReady)
        {
            // ダンジョン入場直後は非表示から始める。
            _dungeonBaselineReady = true;
            _dungeonLastGold = gold;
            _canvasGroup.alpha = _dungeonHideAt > Time.unscaledTime ? 1f : 0f;
            return;
        }

        // CoinGainEvents を通らない増加経路のフォールバック。
        if (gold > _dungeonLastGold + 0.0001f)
            ExtendDungeonVisibility();

        _dungeonLastGold = gold;

        // カウントアップ中は消さない。
        if (!Mathf.Approximately(_shownGold, Mathf.Max(0f, gold - _withheldGain)) || _withheldGain > 0)
            ExtendDungeonVisibility();

        float remain = _dungeonHideAt - Time.unscaledTime;
        float fade = Mathf.Max(0.05f, dungeonFadeSeconds);
        _canvasGroup.alpha = remain <= 0f ? 0f : Mathf.Clamp01(remain / fade);
    }

    void ResetDungeonBaseline()
    {
        _dungeonBaselineReady = false;
        _dungeonHideAt = 0f;
        _withheldGain = 0;
        _shownGoldReady = false;
        if (_canvasGroup != null && IsDungeonScene(SceneManager.GetActiveScene()))
            _canvasGroup.alpha = 0f;
    }

    void HandleLanguageChanged(GameLanguage _)
    {
        // 言語でフォントが差し替わると '0' の送り幅も変わる。引き直させる。
        _digitEmReady = false;
        _lastText = string.Empty;
        RefreshUi();
    }

    public static void RefreshIfActive()
    {
        if (!ShouldShowInScene(SceneManager.GetActiveScene()))
        {
            GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
            if (canvasRoot == null)
                return;

            PlayerWalletGoldHud hud = canvasRoot.GetComponentInChildren<PlayerWalletGoldHud>(true);
            hud?.HideForUnsupportedScene();
            return;
        }

        GameObject root = MainCanvasUtility.Find(includeInactive: true);
        if (root == null)
            return;

        PlayerWalletGoldHud activeHud = root.GetComponentInChildren<PlayerWalletGoldHud>(true);
        if (activeHud == null)
            return;

        if (!activeHud.gameObject.activeSelf)
            activeHud.gameObject.SetActive(true);

        activeHud.ForceRefresh();
    }

    public void ForceRefresh()
    {
        _lastText = string.Empty;
        _digitEmReady = false;
        ResetDungeonBaseline();
        RefreshUi();
        TickVisibility(SceneManager.GetActiveScene());
        EnsureDrawOrder();
    }

    void HideForUnsupportedScene()
    {
        _lastText = string.Empty;
        if (gameObject.activeSelf)
            gameObject.SetActive(false);
    }

    /// <summary>
    /// **配置はプレハブが持つ。コードからは触らない。**
    ///
    /// <para>
    /// 以前はここで anchoredPosition・サイズ・fontSize・alignment を毎回上書きしていたので、
    /// <b>Inspector で位置やサイズを直しても起動と同時に捨てられていた</b>
    /// （プレハブの (50, -40) が (0, -28) に戻る）。台座を付けるにあたって、
    /// 見た目の責任をプレハブ側へ一本化した。
    /// </para>
    ///
    /// <para>
    /// 色だけはここで持つ。<see cref="_baseColor"/> はパンチ演出の戻り先でもあるので、
    /// コードとプレハブで食い違うと取得のたびに色が飛ぶ。
    /// </para>
    ///
    /// <para>
    /// <b>ラベルは右揃えにしてある（プレハブ側の設定）。戻さないこと。</b>
    /// 左揃えだと桁数が変わった瞬間に末尾の「G」が横に飛ぶ。動いたという信号だけが目に残って、
    /// 肝心の額が読めない。右揃えなら「G」と一の位が常に同じ位置に居座り、
    /// 変わるのは字の無い左側の余白だけになる。
    /// コイン印は左端固定、ラベルは右端固定で、左右のインセットはどちらも 16。
    /// </para>
    /// </summary>
    void ApplyPresentation()
    {
        if (walletLabel == null)
            return;

        walletLabel.color = _baseColor;
        walletLabel.raycastTarget = false;

        if (coinMark != null)
            coinMark.color = _baseColor;
    }

    void RefreshUi()
    {
        if (walletLabel == null)
            return;

        if (!ShouldShowInScene(SceneManager.GetActiveScene()))
        {
            HideForUnsupportedScene();
            return;
        }

        if (!gameObject.activeSelf)
            gameObject.SetActive(true);

        if (!_shownGoldReady)
        {
            _shownGoldReady = true;
            _shownGold = Mathf.Max(0f, ResolveOwnedGold() - _withheldGain);
        }

        string text = GameStrings.FormatWallet(Mathf.Floor(_shownGold));
        if (text == _lastText)
            return;

        _lastText = text;
        walletLabel.text = BuildLabelText(text);
    }

    // ----------------------------------------------------------------- 数字の等幅化

    /// <summary>
    /// 数字の連なりだけを &lt;mspace&gt; で囲う。囲えないときは素の文字列をそのまま返す。
    /// </summary>
    string BuildLabelText(string raw)
    {
        if (!monospaceDigits || string.IsNullOrEmpty(raw))
            return raw;

        float em = ResolveDigitEm();
        if (em <= 0f)
            return raw;

        _textBuilder ??= new StringBuilder(48);
        _textBuilder.Clear();

        string open = "<mspace=" + em.ToString("0.###", CultureInfo.InvariantCulture) + "em>";

        int i = 0;
        while (i < raw.Length)
        {
            if (!char.IsDigit(raw[i]))
            {
                _textBuilder.Append(raw[i]);
                i++;
                continue;
            }

            int start = i;
            while (i < raw.Length && char.IsDigit(raw[i]))
                i++;

            _textBuilder.Append(open).Append(raw, start, i - start).Append("</mspace>");
        }

        return _textBuilder.ToString();
    }

    /// <summary>
    /// フォントの '0' から送り幅を em で引く。**決め打ちの数値を書かないこと。**
    /// 言語切り替えでフォントが差し替わる可能性があるので、キャッシュは
    /// <see cref="HandleLanguageChanged"/> で捨てる。
    /// </summary>
    float ResolveDigitEm()
    {
        if (_digitEmReady)
            return _digitEm;

        _digitEmReady = true;
        _digitEm = 0f;

        TMP_FontAsset font = walletLabel != null ? walletLabel.font : null;
        if (font == null || font.faceInfo.pointSize <= 0)
            return _digitEm;

        // ダイナミックフォントだと初回はまだアトラスに '0' が無い。tryAddCharacter で入れさせる。
        if (!font.HasCharacter('0', searchFallbacks: false, tryAddCharacter: true))
            return _digitEm;

        if (!font.characterLookupTable.TryGetValue('0', out TMP_Character zero)
            || zero == null || zero.glyph == null)
            return _digitEm;

        _digitEm = zero.glyph.metrics.horizontalAdvance / font.faceInfo.pointSize;
        return _digitEm;
    }

    void EnsureDrawOrder()
    {
        if (!ShouldShowInScene(SceneManager.GetActiveScene()))
            return;

        Transform canvasRoot = transform.parent;
        if (canvasRoot == null)
            return;

        if (transform.GetSiblingIndex() != canvasRoot.childCount - 1)
            transform.SetAsLastSibling();
    }

    static float ResolveOwnedGold()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot || session.ActiveSave == null)
            return 0f;

        return Mathf.Max(0f, session.ActiveSave.walletGold);
    }

    static bool ShouldShowInScene(Scene scene) =>
        scene.IsValid()
        && (scene.name == GameSessionState.ShopSceneName || scene.name == DungeonSceneName);

    static bool IsDungeonScene(Scene scene) => scene.IsValid() && scene.name == DungeonSceneName;
}
