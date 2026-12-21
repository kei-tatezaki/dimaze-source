using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// プレイヤーの被ダメージ数字。
/// 1) 自キャラ頭上に赤く出る → 2) その場で揺れながら少し沈む → 3) HP ゲージの削れ位置へ吸い込まれる → 4) 着弾でゲージを揺らす。
///
/// 敵の数字（白・上に浮く）とは色も動きも逆にして、同じ画面で混ざらないようにしている。
/// 最初は目に入る自キャラ付近に出し、そのまま HP ゲージへ視線を運ぶのが狙い。
///
/// <para>
/// <b>毒・火傷などの継続ダメージも出す。</b>ただし 1 ティックごとに数字を投げると、
/// 0.8 秒おきに小さい数字が飛び交って「殴られた」と区別がつかなくなる。
/// そこで継続ダメージは<b>1 つの数字に足し込み続け</b>、刻みが止まってから
/// ゲージへ飛ばす。色も状態異常の色（毒＝緑・火傷＝橙）にして、
/// 打撃の赤とは別物だと一目で分かるようにしている。
/// </para>
///
/// <see cref="Health.AnyDamageApplied"/> を購読するので、シーンやプレハブへの配置は不要（実行時に自動生成）。
/// 数字のグリフは敵用と同じ Resources/Combat/DamagePopup_Container のスプライトを使う。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDamageNumberPresenter : MonoBehaviour
{
    public static PlayerDamageNumberPresenter Instance { get; private set; }

    const string DigitTemplateResourcesPath = "Combat/DamagePopup_Container";
    const int MaxGlyphs = 8;
    const int MaxPopups = 12;

    [Header("見た目")]
    [SerializeField] Color fillColor = new(1f, 0.26f, 0.22f, 1f);
    [SerializeField] Color outlineColor = new(0.12f, 0.02f, 0.03f, 1f);
    [SerializeField, Min(8f)] float digitSizePixels = 64f;
    [SerializeField, Min(1f)] float spacingPixels = 46f;
    [SerializeField, Min(1f)] float outlineScaleMultiplier = 1.1f;
    [Tooltip("敵の数字と揃えて小数第1位まで出す。")]
    [SerializeField, Range(0, 2)] int decimalPlaces = 1;
    [SerializeField, Range(0.2f, 1f)] float decimalPointAdvanceRatio = 0.45f;
    [SerializeField, Range(0.1f, 0.6f)] float decimalPointSizeRatio = 0.26f;
    [SerializeField, Range(0f, 0.6f)] float decimalPointBaselineRatio = 0.3f;
    [SerializeField] Vector2 referenceResolution = new(1920f, 1080f);

    [Header("出現位置")]
    [Tooltip("CharacterController の頭頂からさらに上へ持ち上げる量（m）。")]
    [SerializeField, Min(0f)] float liftAboveHead = 0.35f;
    [Tooltip("CharacterController が無いときの頭の高さ（m）。")]
    [SerializeField] float fallbackHeadHeight = 1.9f;
    [Tooltip("前の数字がまだ残っているとき、左右交互にずらす量（px）。")]
    [SerializeField, Min(0f)] float alternateSideOffset = 40f;

    [Header("タイミング（秒）")]
    [SerializeField, Min(0.01f)] float popSeconds = 0.15f;
    [SerializeField, Min(0f)] float holdSeconds = 0.25f;
    [SerializeField, Min(0.05f)] float flySeconds = 0.4f;

    [Header("動き")]
    [SerializeField, Min(1f)] float popStartScale = 1.35f;
    [Tooltip("溜めの間に沈む量（px）。敵の数字は上に浮くので、こちらは下へ。")]
    [SerializeField, Min(0f)] float sinkPixels = 22f;
    [SerializeField, Min(0f)] float holdShakePixels = 7f;
    [Tooltip("HP ゲージへ飛ぶときのカーブの膨らみ（px）。")]
    [SerializeField] float flyCurveHeight = 90f;
    [SerializeField, Range(0.1f, 1f)] float arriveScale = 0.55f;
    [Tooltip("true ならゲージの今の残量位置（削れている所）へ飛ぶ。false ならゲージ中央。")]
    [SerializeField] bool aimAtGaugeTip = true;

    [Header("合算")]
    [Tooltip("まだ飛び立っていない数字があれば、前の被弾からこの秒数以内の被弾は足し込む。")]
    [SerializeField, Min(0f)] float mergeWindowSeconds = 0.3f;
    [Tooltip("合算し続けて飛び立てなくならないよう、1つの数字が溜めに居られる上限（秒）。")]
    [SerializeField, Min(0.1f)] float maxMergeAgeSeconds = 0.9f;

    [Header("大ダメージ")]
    [Tooltip("最大 HP に対してこの割合以上なら大ダメージ扱い。")]
    [SerializeField, Range(0.05f, 1f)] float heavyHitRatio = 0.2f;
    [SerializeField, Min(1f)] float heavyHitScale = 1.35f;

    [Header("着弾時のゲージの揺れ")]
    [SerializeField, Min(0f)] float gaugeShakePixels = 6f;
    [SerializeField, Min(0f)] float heavyGaugeShakePixels = 14f;
    [SerializeField, Min(0.02f)] float gaugeShakeSeconds = 0.22f;

    [Header("継続ダメージ（毒・火傷）")]
    [Tooltip("継続ダメージでも数字を出す。刻みごとではなく、1つの数字に足し込み続ける。")]
    [SerializeField] bool showDamageOverTime = true;
    [Tooltip("打撃より控えめに。画面の主役はあくまで「今殴られた」のほう。")]
    [SerializeField, Range(0.3f, 1.5f)] float dotScale = 0.78f;
    [Tooltip("刻みが止まったと判断するまでの待ち時間（秒）。ティック間隔より長くすること。")]
    [SerializeField, Min(0.1f)] float dotHoldSeconds = 1.4f;
    [Tooltip("この秒数以内の次の刻みは同じ数字に足し込む。ティック間隔より長くすること。")]
    [SerializeField, Min(0.1f)] float dotMergeWindowSeconds = 1.5f;
    [Tooltip("1つの数字が足し込まれ続けられる上限（秒）。長い毒はここで一度ゲージへ流す。")]
    [SerializeField, Min(0.5f)] float dotMaxMergeAgeSeconds = 20f;
    [Tooltip("足し込みのたびに跳ねる強さ。打撃より小さくして、うるさくしない。")]
    [SerializeField, Min(1f)] float dotPopStartScale = 1.14f;
    [Tooltip("継続ダメージが着弾したときのゲージの揺れ（px）。0 で揺らさない。")]
    [SerializeField, Min(0f)] float dotGaugeShakePixels = 3f;
    [Tooltip("状態異常の色（毒＝緑・火傷＝橙）で出す。false なら打撃と同じ赤。")]
    [SerializeField] bool tintDotByAilment = true;

    sealed class Popup
    {
        public RectTransform Root;
        public readonly Image[] Outlines = new Image[MaxGlyphs];
        public readonly Image[] Fills = new Image[MaxGlyphs];
        public Health Victim;
        public float Amount;
        public float Elapsed;
        public float Age;
        public float FlyElapsed;
        public float SideOffset;
        public float BaseScale;
        public float HoldSeconds;
        public float PopStartScale;
        public Color Tint;
        public bool IsDot;
        public bool Heavy;
        public bool Flying;
        public bool Active;
        public bool HasHead;
        public Vector2 LastHead;
        public Vector2 FlyStart;
    }

    readonly List<Popup> _popups = new();

    Canvas _canvas;
    RectTransform _canvasRect;
    Sprite[] _outlineSprites;
    Sprite[] _fillSprites;
    Sprite _dotOutlineSprite;
    Sprite _dotFillSprite;
    bool _templateResolved;
    bool _templateWarned;
    int _sideToggle = 1;

    PlayerHpGaugeHud _hud;
    RectTransform _gaugeRect;
    RectTransform _shakeTarget;
    Vector2 _shakeBase;
    float _shakeRemaining;
    float _shakeAmplitude;

    // 状態異常の色を正確に当てるための受け渡し。
    // Health.TakeDamage → AnyDamageApplied → AilmentTickDamage の順に飛ぶので、
    // 数字を作った直後の同じフレームに来た刻みだけを、その数字の色として採用する。
    PlayerStatusAilmentController _ailments;
    Popup _pendingDotPopup;
    int _pendingDotFrame = -1;

    static Sprite s_generatedDot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void BootstrapIfMissing()
    {
        if (Instance != null)
            return;

        PlayerDamageNumberPresenter existing = FindFirstObjectByType<PlayerDamageNumberPresenter>();
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        var go = new GameObject(nameof(PlayerDamageNumberPresenter));
        go.AddComponent<PlayerDamageNumberPresenter>();
        DontDestroyOnLoad(go);
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (transform.parent == null)
            DontDestroyOnLoad(gameObject);
    }

    void OnEnable()
    {
        Health.AnyDamageApplied -= HandleAnyDamageApplied;
        Health.AnyDamageApplied += HandleAnyDamageApplied;
    }

    void OnDisable()
    {
        Health.AnyDamageApplied -= HandleAnyDamageApplied;
        UnsubscribeAilments();
        StopGaugeShake();
        for (int i = 0; i < _popups.Count; i++)
            Release(_popups[i]);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    // ───────────────────────── 受信 ─────────────────────────

    void HandleAnyDamageApplied(Health victim, float damage, DamageHitContext context)
    {
        if (victim == null || damage <= 0f || !victim.CompareTag("Player"))
            return;

        bool isDot = context.IsDamageOverTime;

        if (isDot)
        {
            if (!showDamageOverTime)
                return;

            // SuppressFloatingNumber はここでは見ない。
            // あのフラグは「敵に出すような跳ねる数字を出すな」の意味で立てられていて、
            // 継続ダメージには既定で付いている。こちらは足し込む別物の表示なので、
            // 出すか出さないかは showDamageOverTime だけで決める。
        }
        else if (context.SuppressFloatingNumber)
        {
            return;
        }

        if (!EnsureTemplate() || !EnsureCanvas())
            return;

        Color tint = fillColor;
        if (isDot && tintDotByAilment)
            tint = ResolveDotTint(victim);

        // 直前の数字がまだ溜め中なら足し込む（連続ヒットで画面が数字だらけにならないように）
        Popup merge = FindMergeTarget(victim, isDot);
        if (merge != null)
        {
            merge.Amount += damage;
            merge.Elapsed = 0f;   // もう一度ポンと出し直して「増えた」を見せる
            if (isDot && tintDotByAilment)
                merge.Tint = tint;
            ApplyHeavy(merge, victim);
            SetNumber(merge, merge.Amount);

            if (isDot)
                MarkPendingDot(merge);
            return;
        }

        Popup p = Acquire();
        if (p == null)
            return;

        p.Victim = victim;
        p.Amount = damage;
        p.Elapsed = 0f;
        p.Age = 0f;
        p.FlyElapsed = 0f;
        p.Flying = false;
        p.HasHead = false;
        p.IsDot = isDot;
        p.Tint = tint;
        p.HoldSeconds = isDot ? dotHoldSeconds : holdSeconds;
        p.PopStartScale = isDot ? dotPopStartScale : popStartScale;
        p.SideOffset = HasOtherActive(p, victim) ? alternateSideOffset * NextSide() : 0f;
        ApplyHeavy(p, victim);
        SetNumber(p, damage);

        p.Active = true;
        p.Root.gameObject.SetActive(true);
        p.Root.SetAsLastSibling();
        TickPopup(p, 0f);

        if (isDot)
            MarkPendingDot(p);
    }

    void ApplyHeavy(Popup p, Health victim)
    {
        // 継続ダメージは合計が膨らむので、大ダメージ扱いにすると毒が主役になってしまう。
        if (p.IsDot)
        {
            p.Heavy = false;
            p.BaseScale = dotScale;
            return;
        }

        float ratio = p.Amount / Mathf.Max(1f, victim.maxHealth);
        p.Heavy = ratio >= heavyHitRatio;
        p.BaseScale = p.Heavy ? heavyHitScale : 1f;
    }

    Popup FindMergeTarget(Health victim, bool isDot)
    {
        float window = isDot ? dotMergeWindowSeconds : mergeWindowSeconds;
        float maxAge = isDot ? dotMaxMergeAgeSeconds : maxMergeAgeSeconds;
        if (window <= 0f)
            return null;

        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            Popup p = _popups[i];
            if (!p.Active || p.Flying || p.Victim != victim)
                continue;

            // 打撃と継続ダメージは足し合わせない。混ぜると色も意味も濁る。
            if (p.IsDot != isDot)
                continue;

            if (p.Elapsed <= window && p.Age <= maxAge)
                return p;
        }

        return null;
    }

    bool HasOtherActive(Popup self, Health victim)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            Popup p = _popups[i];
            if (p != self && p.Active && p.Victim == victim)
                return true;
        }

        return false;
    }

    float NextSide()
    {
        _sideToggle = -_sideToggle;
        return _sideToggle;
    }

    // ───────────────────────── 状態異常の色 ─────────────────────────

    void MarkPendingDot(Popup p)
    {
        EnsureAilmentSubscription();
        _pendingDotPopup = p;
        _pendingDotFrame = Time.frameCount;
    }

    /// <summary>
    /// 刻んだ状態異常の種別がこの直後に飛んでくる。今フレームに作った数字にだけ色を当てる。
    /// </summary>
    void HandleAilmentTickDamage(PlayerStatusAilmentKind kind, int level, float tickDamage)
    {
        if (!tintDotByAilment || _pendingDotPopup == null || _pendingDotFrame != Time.frameCount)
            return;

        if (_pendingDotPopup.Active && _pendingDotPopup.IsDot)
            _pendingDotPopup.Tint = PlayerStatusAilmentPalette.Resolve(kind);

        _pendingDotPopup = null;
        _pendingDotFrame = -1;
    }

    /// <summary>
    /// 種別が分かる前の暫定色。複数かかっているときは代表色（火傷優先）を使う。
    /// 直後に <see cref="HandleAilmentTickDamage"/> が正確な色へ差し替える。
    /// </summary>
    Color ResolveDotTint(Health victim)
    {
        EnsureAilmentSubscription(victim);

        if (_ailments != null
            && PlayerStatusAilmentPalette.TryResolveDominant(_ailments, out Color color, out _))
        {
            return color;
        }

        return PlayerStatusAilmentPalette.Unknown;
    }

    void EnsureAilmentSubscription(Health victim = null)
    {
        if (_ailments != null)
            return;

        PlayerStatusAilmentController found = null;
        if (victim != null)
        {
            found = victim.GetComponentInParent<PlayerStatusAilmentController>();
            if (found == null)
                found = victim.GetComponentInChildren<PlayerStatusAilmentController>(true);
        }

        if (found == null)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player != null)
                found = player.GetComponentInChildren<PlayerStatusAilmentController>(true);
        }

        if (found == null)
            return;

        _ailments = found;
        _ailments.AilmentTickDamage -= HandleAilmentTickDamage;
        _ailments.AilmentTickDamage += HandleAilmentTickDamage;
    }

    void UnsubscribeAilments()
    {
        if (_ailments != null)
            _ailments.AilmentTickDamage -= HandleAilmentTickDamage;

        _ailments = null;
        _pendingDotPopup = null;
        _pendingDotFrame = -1;
    }

    // ───────────────────────── 更新 ─────────────────────────

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;

        // シーンをまたいでプレイヤーが作り直されたら、購読先を取り直す。
        if (_ailments == null)
            _pendingDotPopup = null;

        for (int i = 0; i < _popups.Count; i++)
        {
            if (_popups[i].Active)
                TickPopup(_popups[i], dt);
        }

        TickGaugeShake(dt);
    }

    void TickPopup(Popup p, float dt)
    {
        p.Elapsed += dt;
        p.Age += dt;

        if (!p.Flying)
        {
            if (TryResolveHeadLocal(p.Victim, out Vector2 head))
            {
                p.LastHead = head;
                p.HasHead = true;
            }
            else if (!p.HasHead)
            {
                // 頭が画面外：画面中央やや下に出しておく（そこからゲージへ飛ぶ）
                p.LastHead = new Vector2(0f, -_canvasRect.rect.height * 0.1f);
                p.HasHead = true;
            }

            Vector2 basePos = p.LastHead + new Vector2(p.SideOffset, 0f);
            float scaleMul = 1f;
            Vector2 offset = Vector2.zero;

            if (p.Elapsed < popSeconds)
            {
                // 1) 出現：大きく出て縮む
                float k = p.Elapsed / popSeconds;
                scaleMul = Mathf.LerpUnclamped(p.PopStartScale, 1f, EaseOutBack(k));
            }
            else
            {
                // 2) 溜め：揺れながら沈む
                float h = p.Elapsed - popSeconds;
                float hold = Mathf.Max(0.0001f, p.HoldSeconds);
                float k = Mathf.Clamp01(h / hold);
                float shakeScale = p.IsDot ? 0.4f : (p.Heavy ? 1.6f : 1f);
                float shake = holdShakePixels * shakeScale * (1f - k);
                offset.x = Mathf.Sin(h * 55f) * shake;
                offset.y = -sinkPixels * EaseOutQuad(k);
            }

            Vector2 pos = basePos + offset;
            ApplyTransform(p, pos, p.BaseScale * scaleMul, 1f);

            if (p.Elapsed >= popSeconds + p.HoldSeconds)
            {
                p.Flying = true;
                p.FlyElapsed = 0f;
                p.FlyStart = pos;
            }

            return;
        }

        // 3) HP ゲージへ吸い込まれる
        p.FlyElapsed += dt;
        float t = Mathf.Clamp01(p.FlyElapsed / flySeconds);

        if (TryResolveGaugeTargetLocal(p.Victim, out Vector2 target))
        {
            float e = t * t;   // 加速しながら飛ぶ
            Vector2 control = (p.FlyStart + target) * 0.5f + Vector2.up * flyCurveHeight;
            Vector2 pos = QuadraticBezier(p.FlyStart, control, target, e);
            float scale = p.BaseScale * Mathf.Lerp(1f, arriveScale, e);
            ApplyTransform(p, pos, scale, 1f);

            if (t >= 1f)
            {
                // 4) 着弾：ゲージを揺らす
                float amplitude = p.IsDot
                    ? dotGaugeShakePixels
                    : (p.Heavy ? heavyGaugeShakePixels : gaugeShakePixels);
                StartGaugeShake(amplitude);
                Release(p);
            }
        }
        else
        {
            // HUD が非表示などで行き先が無いときは、その場で消える
            Vector2 pos = p.FlyStart + Vector2.down * (sinkPixels * t);
            ApplyTransform(p, pos, p.BaseScale, 1f - t);
            if (t >= 1f)
                Release(p);
        }
    }

    void ApplyTransform(Popup p, Vector2 anchoredPos, float scale, float alpha)
    {
        p.Root.anchoredPosition = anchoredPos;
        p.Root.localScale = Vector3.one * scale;

        for (int i = 0; i < MaxGlyphs; i++)
        {
            if (!p.Outlines[i].gameObject.activeSelf)
                continue;

            Color o = outlineColor;
            o.a *= alpha;
            p.Outlines[i].color = o;

            Color f = p.Tint;
            f.a *= alpha;
            p.Fills[i].color = f;
        }
    }

    // ───────────────────────── 位置の解決 ─────────────────────────

    bool TryResolveHeadLocal(Health victim, out Vector2 local)
    {
        local = default;
        if (victim == null)
            return false;

        Camera cam = Camera.main;
        if (cam == null)
            return false;

        Vector3 world;
        CharacterController cc = victim.GetComponentInChildren<CharacterController>();
        if (cc != null && cc.enabled)
            world = new Vector3(cc.bounds.center.x, cc.bounds.max.y + liftAboveHead, cc.bounds.center.z);
        else
            world = victim.transform.position + Vector3.up * (fallbackHeadHeight + liftAboveHead);

        Vector3 screen = cam.WorldToScreenPoint(world);
        if (screen.z <= 0f)
            return false;

        return RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out local);
    }

    bool TryResolveGaugeTargetLocal(Health victim, out Vector2 local)
    {
        local = default;
        RectTransform gauge = ResolveGaugeRect();
        if (gauge == null || !gauge.gameObject.activeInHierarchy)
            return false;

        Canvas gaugeCanvas = gauge.GetComponentInParent<Canvas>();
        if (gaugeCanvas == null)
            return false;

        Canvas root = gaugeCanvas.rootCanvas;
        Camera uiCam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;

        var corners = new Vector3[4];
        gauge.GetWorldCorners(corners);
        Vector3 leftMid = (corners[0] + corners[1]) * 0.5f;
        Vector3 rightMid = (corners[2] + corners[3]) * 0.5f;

        float ratio = 0.5f;
        if (aimAtGaugeTip && victim != null)
            ratio = Mathf.Clamp01(victim.HealthRatio01);

        Vector3 world = Vector3.Lerp(leftMid, rightMid, ratio);
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(uiCam, world);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out local);
    }

    RectTransform ResolveGaugeRect()
    {
        if (_gaugeRect != null && _hud != null)
            return _gaugeRect;

        _hud = null;
        _gaugeRect = null;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return null;

        _hud = canvasRoot.GetComponentInChildren<PlayerHpGaugeHud>(true);
        if (_hud == null)
            return null;

        ShapedGradientGaugeImage gauge = _hud.GaugeImage;
        if (gauge != null && gauge.Image != null)
            _gaugeRect = gauge.Image.rectTransform;
        else
            _gaugeRect = _hud.transform as RectTransform;

        return _gaugeRect;
    }

    // ───────────────────────── ゲージの揺れ ─────────────────────────

    void StartGaugeShake(float amplitude)
    {
        if (amplitude <= 0f)
            return;

        RectTransform gauge = ResolveGaugeRect();
        if (gauge == null)
            return;

        Slider slider = gauge.GetComponentInParent<Slider>();
        RectTransform target = slider != null ? slider.transform as RectTransform : gauge;
        if (target == null)
            return;

        if (_shakeTarget != target)
        {
            StopGaugeShake();
            _shakeTarget = target;
            _shakeBase = target.anchoredPosition;
        }
        else if (_shakeRemaining <= 0f)
        {
            _shakeBase = target.anchoredPosition;
        }

        _shakeRemaining = gaugeShakeSeconds;
        _shakeAmplitude = Mathf.Max(amplitude, _shakeAmplitude * (_shakeRemaining / gaugeShakeSeconds));
    }

    void TickGaugeShake(float dt)
    {
        if (_shakeTarget == null || _shakeRemaining <= 0f)
            return;

        _shakeRemaining -= dt;
        if (_shakeRemaining <= 0f)
        {
            _shakeTarget.anchoredPosition = _shakeBase;
            _shakeAmplitude = 0f;
            return;
        }

        float k = _shakeRemaining / gaugeShakeSeconds;
        float time = Time.unscaledTime;
        Vector2 offset = new Vector2(Mathf.Sin(time * 70f), Mathf.Cos(time * 53f) * 0.5f) * (_shakeAmplitude * k);
        _shakeTarget.anchoredPosition = _shakeBase + offset;
    }

    void StopGaugeShake()
    {
        if (_shakeTarget != null && _shakeRemaining > 0f)
            _shakeTarget.anchoredPosition = _shakeBase;

        _shakeTarget = null;
        _shakeRemaining = 0f;
        _shakeAmplitude = 0f;
    }

    // ───────────────────────── 数字の組み立て ─────────────────────────

    void SetNumber(Popup p, float amount)
    {
        string text = DamagePopup.IntegerNumbers   // 2026-11-16 本人「整数にする」（敵の数字と同じ）
            ? (amount <= 0f ? "0" : Mathf.Max(1, Mathf.RoundToInt(amount)).ToString())
            : Mathf.Max(0f, amount).ToString("F" + decimalPlaces);
        int count = Mathf.Min(text.Length, MaxGlyphs);

        float totalWidth = 0f;
        for (int i = 0; i < count; i++)
            totalWidth += AdvanceFor(text[i]);

        float cursor = -totalWidth * 0.5f;

        for (int i = 0; i < MaxGlyphs; i++)
        {
            bool visible = i < count;
            p.Outlines[i].gameObject.SetActive(visible);
            p.Fills[i].gameObject.SetActive(visible);
            if (!visible)
                continue;

            char c = text[i];
            bool isPoint = c == '.' || c == ',';
            float advance = AdvanceFor(c);

            float y = isPoint ? -digitSizePixels * decimalPointBaselineRatio : 0f;
            Vector2 pos = new(cursor + advance * 0.5f, y);
            cursor += advance;

            float size = isPoint ? digitSizePixels * decimalPointSizeRatio : digitSizePixels;

            RectTransform outlineRect = p.Outlines[i].rectTransform;
            RectTransform fillRect = p.Fills[i].rectTransform;
            outlineRect.anchoredPosition = pos;
            fillRect.anchoredPosition = pos;
            outlineRect.sizeDelta = Vector2.one * size * outlineScaleMultiplier;
            fillRect.sizeDelta = Vector2.one * size;

            if (isPoint)
            {
                p.Outlines[i].sprite = _dotOutlineSprite;
                p.Fills[i].sprite = _dotFillSprite;
            }
            else
            {
                int n = Mathf.Clamp(c - '0', 0, 9);
                p.Outlines[i].sprite = _outlineSprites[n];
                p.Fills[i].sprite = _fillSprites[n];
            }
        }
    }

    float AdvanceFor(char c) =>
        c == '.' || c == ',' ? spacingPixels * decimalPointAdvanceRatio : spacingPixels;

    // ───────────────────────── プール・Canvas ─────────────────────────

    Popup Acquire()
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            if (!_popups[i].Active)
                return _popups[i];
        }

        if (_popups.Count < MaxPopups)
        {
            Popup created = CreatePopup(_popups.Count);
            _popups.Add(created);
            return created;
        }

        // 上限なら一番古いものを使い回す
        Popup oldest = null;
        for (int i = 0; i < _popups.Count; i++)
        {
            if (oldest == null || _popups[i].Age > oldest.Age)
                oldest = _popups[i];
        }

        return oldest;
    }

    void Release(Popup p)
    {
        if (p == null)
            return;

        if (_pendingDotPopup == p)
        {
            _pendingDotPopup = null;
            _pendingDotFrame = -1;
        }

        p.Active = false;
        p.Victim = null;
        if (p.Root != null)
            p.Root.gameObject.SetActive(false);
    }

    Popup CreatePopup(int index)
    {
        var p = new Popup();
        p.Root = CreateRect($"PlayerDamageNumber_{index}", _canvasRect);
        p.Tint = fillColor;
        p.HoldSeconds = holdSeconds;
        p.PopStartScale = popStartScale;
        p.BaseScale = 1f;

        for (int i = 0; i < MaxGlyphs; i++)
        {
            RectTransform slot = CreateRect($"Glyph_{i}", p.Root);
            p.Outlines[i] = CreateImage("Outline", slot);
            p.Fills[i] = CreateImage("Fill", slot);
        }

        p.Root.gameObject.SetActive(false);
        return p;
    }

    bool EnsureCanvas()
    {
        if (_canvas != null)
            return true;

        var go = new GameObject("PlayerDamageNumberCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        _canvasRect = (RectTransform)go.transform;
        _canvasRect.SetParent(transform, false);

        _canvas = go.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 31990;   // 敵のダメージ数字（32000）のすぐ下

        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        return true;
    }

    bool EnsureTemplate()
    {
        if (_templateResolved)
            return true;

        DamagePopup template = Resources.Load<DamagePopup>(DigitTemplateResourcesPath);
        if (template == null
            || template.outlineSprites == null || template.outlineSprites.Length < 10
            || template.fillSprites == null || template.fillSprites.Length < 10)
        {
            if (!_templateWarned)
            {
                _templateWarned = true;
                Debug.LogWarning(
                    $"[{nameof(PlayerDamageNumberPresenter)}] Resources/{DigitTemplateResourcesPath} の数字スプライトが見つかりません。",
                    this);
            }

            return false;
        }

        _outlineSprites = template.outlineSprites;
        _fillSprites = template.fillSprites;
        Sprite dot = ResolveDotSprite();
        _dotOutlineSprite = template.decimalPointOutlineSprite != null ? template.decimalPointOutlineSprite : dot;
        _dotFillSprite = template.decimalPointFillSprite != null ? template.decimalPointFillSprite : dot;
        _templateResolved = true;
        return true;
    }

    static Sprite ResolveDotSprite()
    {
        if (s_generatedDot != null)
            return s_generatedDot;

        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };

        float center = (size - 1) * 0.5f;
        float radius = size * 0.5f - 1f;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
                float a = Mathf.Clamp01(radius - d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, true);

        s_generatedDot = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        s_generatedDot.name = "PlayerDamageNumberDot";
        s_generatedDot.hideFlags = HideFlags.HideAndDontSave;
        return s_generatedDot;
    }

    static RectTransform CreateRect(string objectName, Transform parent)
    {
        var go = new GameObject(objectName, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        return rect;
    }

    static Image CreateImage(string objectName, Transform parent)
    {
        RectTransform rect = CreateRect(objectName, parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = true;
        return image;
    }

    // ───────────────────────── イージング ─────────────────────────

    static float EaseOutQuad(float t) => 1f - (1f - t) * (1f - t);

    static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    static Vector2 QuadraticBezier(Vector2 a, Vector2 b, Vector2 c, float t)
    {
        float u = 1f - t;
        return u * u * a + 2f * u * t * b + t * t * c;
    }
}
