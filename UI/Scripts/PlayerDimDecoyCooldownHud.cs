using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// DIM DECOY（R）のクールダウンを表示する四角アイコン。
///
/// UI の実体は Main Canvas.prefab の PlayerPanel 配下に置いてある。
/// このスクリプトは組み立てをせず、割り当てられた参照を毎フレーム更新するだけ。
/// 位置・大きさ・色は Inspector と Scene ビューで直接いじる。
///
/// 組み立て直したいときは メニュー DIMAZE/DIM Decoy/クールダウンHUDを組み立て直す。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDimDecoyCooldownHud : MonoBehaviour
{
    public enum CooldownStyle
    {
        /// <summary>時計回りに開いていく扇形。角度がそのまま残り時間になる。</summary>
        RadialClock,

        /// <summary>黒が上へしまわれていく。</summary>
        VerticalWipe,
    }

    [Header("参照（ビルダーが自動で入れる）")]
    [SerializeField] CanvasGroup canvasGroup;
    [SerializeField] Image borderImage;
    [SerializeField] Image iconImage;
    [SerializeField] Image cooldownOverlay;
    [SerializeField] Image readyFlash;
    [SerializeField] TextMeshProUGUI secondsLabel;

    [Tooltip("枠の右下に出す操作キー。未設定なら子の \"KeyLabel\" を自動で拾う。"
        + "キーボードなら R、パッドなら R2 に毎回貼り替える。")]
    [SerializeField] TextMeshProUGUI keyLabel;

    [Tooltip("ON: 刻印を文字ではなくボタンの絵（InputGlyphChip）で描く。キーボードは R のキーキャップ、"
        + "パッドは R2 の肩ボタン。細い文字だけだと装飾に見えて、押すボタンだと読まれない。")]
    [SerializeField] bool keyLabelAsGlyph = true;

    [Tooltip("ボタンの絵を置く角（0..1）と、そこからのずらし。")]
    [SerializeField] Vector2 keycapAnchor = new(1f, 0f);
    [SerializeField] Vector2 keycapOffset = new(-10f, 10f);
    [SerializeField, Min(8f)] float keycapHeight = 60f;

    [Tooltip("発動に使う InputAction。割り当てを変えたら表示もついてくる。")]
    [SerializeField] string castActionPath = "Player/Decoy";

    [Header("クールダウンの見せ方")]
    [SerializeField] CooldownStyle cooldownStyle = CooldownStyle.RadialClock;

    // 色は UiTheme：準備完了＝次元の紫、クールダウン中＝沈めた灰紫。
    static Color borderReadyColor => UiTheme.VoidLight;
    static Color borderCooldownColor => new(0.29f, 0.27f, 0.32f, 1f);
    static Color iconReadyColor => Color.white;
    static Color iconCooldownColor => new(0.43f, 0.41f, 0.47f, 1f);

    [Header("演出")]
    [Tooltip("クールダウンが明けた瞬間の白フラッシュと跳ねの長さ（実時間）。0 で無効。")]
    [SerializeField, Min(0f)] float readyFlashSeconds = 0.22f;

    [Tooltip("明けた瞬間の拡大率。1 で跳ねない。")]
    [SerializeField, Range(1f, 1.5f)] float readyPopScale = 1.16f;

    [Header("スキルを獲得したとき（枠に入る）")]
    [Tooltip("飛んできたアイコンが着弾した瞬間の、白フラッシュと跳ねの長さ（実時間）。"
        + "クールダウン明けより長く・大きくしてある ―― こちらはランに一度しか起きない。")]
    [SerializeField, Min(0f)] float acquirePopSeconds = 0.45f;

    [Tooltip("着弾の瞬間の拡大率。")]
    [SerializeField, Range(1f, 2.5f)] float acquirePopScale = 1.8f;

    [Tooltip("アイコンが飛んでいる間、枠を隠しておく時間の上限（実時間秒）。"
        + "演出側が着弾を報告し損ねても、この時間で必ず出す。"
        + "枠が永久に出ないほうが、演出が飛ぶより遥かに悪い。")]
    [SerializeField, Min(0.5f)] float acquireRevealFailSafeSeconds = 3f;

    [Header("押したが出なかったとき（スカッ）")]
    [SerializeField] UiWhiffShake whiffShake = new();

    // 揺れている間に枠へ混ぜる色。「今は無理」を色でも返す。
    static Color whiffTintColor => UiTheme.Danger;

    [Header("スキルが無いとき")]
    [Tooltip("ON: PlayerDimDecoySkill が見つからない間は隠す。"
        + " OFF: 見た目確認のため常に出したままにする（編集中に便利）。")]
    [SerializeField] bool hideWhenSkillMissing = true;

    [Header("飲める攻撃が来ている合図")]
    [Tooltip("脈打つときの色。<b>吸引シャードと同じ色にすること。</b>\n\n"
        + "敵の側で光っている物と、手元で光っている物が同じ色なら"
        + "「あれとこれは同じ話だ」が説明なしで繋がる。色を変えると別の合図になる。")]
    [SerializeField] Color incomingGlowColor = new(0.55f, 0.85f, 1f, 1f);

    [Tooltip("脈打つときにどこまで大きくなるか。")]
    [SerializeField, Range(1f, 1.6f)] float incomingGlowScale = 1.18f;

    [Tooltip("1秒あたりの脈の回数。速すぎると警告に、遅すぎると呼吸に見える。")]
    [SerializeField, Range(0.5f, 8f)] float incomingGlowPulsesPerSecond = 3.2f;

    /// <summary>合図の強さ。立ち上がりは速く、戻りはゆっくり。</summary>
    float incomingGlowWeight;

    // ── 内部 ──────────────────────────────────────

    // ドレインホール（前方へ押し出す網）と DIM DECOY（その場に凍結する囮）は同じ枠に出る。
    // 生きている方を拾う。両方いる場合は NET を優先する。
    ISkillCooldownSource skill;
    MonoBehaviour skillBehaviour;
    ISkillCooldownSource subscribedSkill;
    RectTransform rootRect;
    CooldownStyle appliedStyle;
    Vector2 restAnchoredPosition;

    static PlayerDimDecoyCooldownHud s_instance;

    float lastRemaining = -1f;
    int lastShownSeconds = -1;
    bool wasOnCooldown;
    float flashTimer;
    float flashDuration = 0.22f;
    float flashPeakScale = 1.16f;
    bool acquireHold;
    float acquireHoldSeconds;
    float rebindTimer;
    float missingSkillSeconds;
    bool missingSkillWarned;

    void Awake()
    {
        rootRect = GetComponent<RectTransform>();
        ResolveKeyLabel();
        restAnchoredPosition = rootRect.anchoredPosition;

        appliedStyle = cooldownStyle;
        ApplyCooldownStyle();
    }

    void OnEnable()
    {
        s_instance = this;

        // キーボードとパッドで刻印が違う。開くたびに今のデバイスで貼り直し、
        // 以後は設定が変わった通知だけで貼り替える（毎フレーム触らない）。
        ApplyKeyLabel();
        GameSettings.InteractionInputDeviceChanged += HandleInputDeviceChanged;
        InputRebindRow.BindingsChanged += ApplyKeyLabel;

        lastRemaining = -1f;
        lastShownSeconds = -1;
        flashTimer = 0f;
        rebindTimer = 0f;
    }

    void OnDisable()
    {
        GameSettings.InteractionInputDeviceChanged -= HandleInputDeviceChanged;
        InputRebindRow.BindingsChanged -= ApplyKeyLabel;

        if (s_instance == this)
            s_instance = null;

        Unsubscribe();
    }

    void OnDestroy()
    {
        if (s_instance == this)
            s_instance = null;

        Unsubscribe();
    }

    // ── 獲得演出（スキルが枠に入る）──────────────────────────

    /// <summary>今画面に出ている枠。獲得演出の着地点を探すのに使う。</summary>
    public static PlayerDimDecoyCooldownHud FindActiveInstance() =>
        s_instance != null
            ? s_instance
            : FindFirstObjectByType<PlayerDimDecoyCooldownHud>(FindObjectsInactive.Exclude);

    /// <summary>枠に表示しているアイコン。獲得演出が飛ばす絵に使い回す。</summary>
    public Sprite SlotIconSprite => iconImage != null ? iconImage.sprite : null;

    /// <summary>
    /// 枠のスクリーン中心。獲得演出のアイコン飛行の着地点。
    /// </summary>
    public bool TryGetSlotScreenCenter(out Vector2 screenCenter)
    {
        screenCenter = default;

        RectTransform target = iconImage != null
            ? iconImage.rectTransform
            : GetComponent<RectTransform>();
        if (target == null)
            return false;

        var corners = new Vector3[4];
        target.GetWorldCorners(corners);
        Vector3 worldCenter = (corners[0] + corners[2]) * 0.5f;

        Camera uiCam = null;
        Canvas canvas = target.GetComponentInParent<Canvas>();
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            uiCam = canvas.worldCamera;

        screenCenter = RectTransformUtility.WorldToScreenPoint(uiCam, worldCenter);
        return true;
    }

    /// <summary>
    /// アイコンが飛んでいる間は枠を隠す。
    ///
    /// 隠さないと、飛んでいる最中に着地点の枠がもう出来上がっていて
    /// <b>何を運んでいるのか分からなくなる</b>。空の場所へ着弾して、そこで枠が生まれる
    /// ―― この順番でないと「入った」に見えない。
    /// </summary>
    public void BeginAcquireReveal()
    {
        acquireHold = true;
        acquireHoldSeconds = 0f;
        SetVisible(false);
    }

    /// <summary>飛んできたアイコンが着弾した。枠を出して、大きく跳ねさせる。</summary>
    public void FinishAcquireReveal()
    {
        acquireHold = false;
        acquireHoldSeconds = 0f;
        StartFlash(acquirePopSeconds, acquirePopScale);
    }

    /// <summary>
    /// 奪ったスキルのアイコンが渦を通り抜けた瞬間の小さな跳ね。
    /// 「敵 → 渦 → 枠」の順で飛ぶので、渦が一度反応すると<b>吸ったから手に入った</b>が繋がる。
    /// </summary>
    public void PlayPassThroughPop() => StartFlash(readyFlashSeconds, readyPopScale);

    void StartFlash(float duration, float peakScale)
    {
        if (duration <= 0f)
            return;

        flashDuration = duration;
        flashPeakScale = peakScale;
        flashTimer = duration;
    }

    void Subscribe(ISkillCooldownSource target)
    {
        if (target == null || ReferenceEquals(subscribedSkill, target))
            return;

        Unsubscribe();
        subscribedSkill = target;
        subscribedSkill.OnCastRejected += HandleCastRejected;
    }

    void Unsubscribe()
    {
        if (subscribedSkill == null)
            return;

        subscribedSkill.OnCastRejected -= HandleCastRejected;
        subscribedSkill = null;
    }

    void HandleCastRejected() => whiffShake.Play();

    /// <summary>
    /// この枠に出すスキルを探す。ドレインホール が生きていればそちら、無ければ DIM DECOY。
    /// どちらも「1つ前に差し出して受けさせる」同じ動詞なので、枠は1つでよい。
    /// </summary>
    void ResolveSkill()
    {
        skill = null;
        skillBehaviour = null;

        // 拾う前は枠に出さない。持っていないスキルのクールダウンが見えていると、
        // スタート部屋で拾う演出が「もう持っている物をもう一度貰った」に見える。
        // 拾う前は 0.5 秒ごとにここへ来るので、シーン全体の検索（FindFirstObjectByType）をやめてプレイヤーの子から探す（2026-10-17 軽量化）
        GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
        var net = playerGo != null ? playerGo.GetComponentInChildren<PlayerDrainHoleSkill>() : null;
        if (net != null && net.isActiveAndEnabled && net.IsGranted)
        {
            skill = net;
            skillBehaviour = net;
            return;
        }

        var decoy = playerGo != null ? playerGo.GetComponentInChildren<PlayerDimDecoySkill>() : null;
        if (decoy != null && decoy.isActiveAndEnabled)
        {
            skill = decoy;
            skillBehaviour = decoy;
        }
    }

    /// <summary>
    /// 枠に出す操作キーの刻印。
    ///
    /// キーボードは <c>R</c>、パッドは <c>R2</c> / <c>RT</c>（つないでいるパッドの刻印）。
    /// <see cref="PlayerDrainHoleSkill"/> / <see cref="PlayerDimDecoySkill"/> の既定バインド
    /// （Player/Decoy = Gamepad R2 / Keyboard R）と同じ呼び名にしてある。
    ///
    /// 表記をここで直に持つ理由は、スキルホットバー（V / Y）と揃えるため。
    /// あちらも同じ形で持っていて、片方だけ仕組みを変えると読み合わせができなくなる。
    /// </summary>
    static string CastKeyLabel
    {
        get
        {
            // キー設定で変えた割り当てを出す（直書きだと表示だけ古いまま残る）。
            bool pad = ActionGlyph.IsPad;
            string key = ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "R");
            return InputGlyphVisuals.ResolveDisplayText(key, pad);
        }
    }

    void HandleInputDeviceChanged(GameSettings.InteractionInputDevice device) => ApplyKeyLabel();

    /// <summary>今のデバイスの刻印を貼る。参照が無ければ何もしない。</summary>
    void ApplyKeyLabel()
    {
        ResolveKeyLabel();

        if (keyLabel == null)
            return;

        if (keyLabelAsGlyph)
        {
            if (keyLabel.text.Length > 0)
                keyLabel.text = string.Empty;
            RebuildGlyph(force: false);
            return;
        }

        string wanted = CastKeyLabel;
        if (keyLabel.text != wanted)
            keyLabel.text = wanted;
    }

    const string GlyphHostName = "CastGlyph";
    RectTransform glyphHost;
    string glyphKeyApplied;
    bool glyphPadApplied;
    GamepadGlyphStyle.Family glyphStyleApplied;

    /// <summary>今のデバイスと割り当てでボタンの絵を描く。変化が無ければ作り直さない。</summary>
    void RebuildGlyph(bool force)
    {
        if (!Application.isPlaying)
            return;

        glyphHost = ActionGlyph.EnsureHost(transform, GlyphHostName, keycapAnchor, keycapOffset);

        bool pad = ActionGlyph.IsPad;
        string key = ActionGlyph.ResolveGlyphKey(castActionPath, pad, pad ? "RT" : "R");
        if (!force && key == glyphKeyApplied && pad == glyphPadApplied && GamepadGlyphStyle.Current == glyphStyleApplied && glyphHost.childCount > 0)
            return;

        glyphKeyApplied = key;
        glyphPadApplied = pad;
        glyphStyleApplied = GamepadGlyphStyle.Current;
        ActionGlyph.Rebuild(glyphHost, key, pad, keycapHeight, keyLabel != null ? keyLabel.font : null);
        glyphHost.SetAsLastSibling();
    }

    /// <summary>
    /// Inspector 未設定でも動くようにする。
    ///
    /// この枠は既存の Main Canvas.prefab に手で組まれていて、
    /// <c>KeyLabel</c> はビルダーが作った時点では参照を繋いでいなかった。
    /// 名前で拾えるようにしておけば、古い prefab をそのまま使っても刻印が切り替わる。
    /// </summary>
    void ResolveKeyLabel()
    {
        if (keyLabel != null)
            return;

        foreach (var label in GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (label != secondsLabel && label.gameObject.name == "KeyLabel")
            {
                keyLabel = label;
                return;
            }
        }
    }

    void Update()
    {
        if (skillBehaviour == null)
        {
            rebindTimer -= Time.unscaledDeltaTime;
            if (rebindTimer <= 0f)
            {
                rebindTimer = 0.5f;
                ResolveSkill();
                if (skill != null)
                    Subscribe(skill);
            }
        }

        TickWhiff();
        TickAcquireHold();

        // キー設定で割り当てが変わったときに追従する。
        if (keyLabelAsGlyph && (Time.frameCount & 15) == 0)
            RebuildGlyph(force: false);

        // skillBehaviour だけを見ていると、実体はあるのに ISkillCooldownSource が
        // 取れていない状態を素通りして、下の Refresh() が毎フレーム
        // NullReferenceException を投げる。両方そろって初めて先へ進める。
        if (skillBehaviour == null || skill == null)
        {
            WarnAboutMissingSkillOnce();
            SetVisible(!hideWhenSkillMissing && !acquireHold);
            if (!hideWhenSkillMissing)
                ShowIdleState();
            return;
        }

        missingSkillSeconds = 0f;

        // 飛行中は隠したまま。着弾（FinishAcquireReveal）で出る。
        SetVisible(!acquireHold);
        Refresh();

        // 色とスケールを最後に上書きする。Refresh の中で
        // SetReadyTint と TickReadyFlash が毎フレーム書き戻すので、
        // その後でないと1フレームおきに消える。
        TickAbsorbableIncomingGlow();
    }

    /// <summary>
    /// 飲める攻撃が出ている間だけ、この枠を脈打たせる。
    ///
    /// <b>遊んだ人が「何が吸えるか分からない」と言った答えがここ。</b>
    /// 敵側にどれだけ丁寧に印を出しても、
    /// <b>「印が無い＝吸えない」は知覚できない</b> ―― 人は無い物に気づけないので、
    /// 突進が来たときに「シャードが出ていないから物理だ」と読むのは
    /// ルールを暗記した人にしかできない。
    ///
    /// 常に視界にある<b>自分の手元</b>が反応すれば、反応しない時との差が体で分かる。
    /// 「無い」を読ませるのではなく、「有る」を毎回見せて差を作る。
    ///
    /// 脈の作り方（PingPong → smoothstep → 色と大きさに同じ値を流す）は
    /// 奪取時のホットバーの光り方と同じにしてある ――
    /// 同じ意味（この技に関係がある）を別の動きで見せると、覚え直しになる。
    /// </summary>
    void TickAbsorbableIncomingGlow()
    {
        bool wanted = AbsorbableThreatSignal.IsActive && DrainHoleGrantState.IsGranted;
        // 2026-11-11: つぼみのアイコンが開花で知らせるので、色と大きさの脈は出さない（本人「吸えはいらない」）
        if (DrainHoleHubVortexVisual.BudIconActive) wanted = false;

        // 立ち上がりは速く、戻りはゆっくり。瞬間的に消すと
        // 「点滅した」だけになって、何が起きたのか読めない。
        float speed = wanted ? 12f : 4.5f;
        incomingGlowWeight = Mathf.MoveTowards(
            incomingGlowWeight, wanted ? 1f : 0f, Time.unscaledDeltaTime * speed);

        if (incomingGlowWeight <= 0.001f)
            return;

        float phase = Time.unscaledTime * incomingGlowPulsesPerSecond;
        float pulse = Mathf.PingPong(phase, 1f);
        pulse = pulse * pulse * (3f - 2f * pulse);

        float amount = pulse * incomingGlowWeight;

        if (borderImage != null)
            borderImage.color = Color.Lerp(borderImage.color, incomingGlowColor, amount);

        if (iconImage != null)
            iconImage.color = Color.Lerp(iconImage.color, incomingGlowColor, amount * 0.7f);

        if (rootRect != null)
        {
            // TickReadyFlash が入れた値の<b>上に</b>掛ける。
            // 代入で上書きすると、クールダウン明けの跳ねと喧嘩して片方が消える。
            float grow = 1f + (incomingGlowScale - 1f) * amount;
            Vector3 s = rootRect.localScale;
            rootRect.localScale = new Vector3(s.x * grow, s.y * grow, 1f);
        }
    }

    /// <summary>
    /// 隠したまま戻ってこない事故を防ぐ。演出側が着弾を報告し損ねても、
    /// 上限時間で勝手に出す ―― 枠が永久に出ないのが一番悪い。
    /// </summary>
    void TickAcquireHold()
    {
        if (!acquireHold)
            return;

        acquireHoldSeconds += Time.unscaledDeltaTime;
        if (acquireHoldSeconds >= acquireRevealFailSafeSeconds)
            FinishAcquireReveal();
    }

    void Refresh()
    {
        // 呼び出し側で弾いているが、再バインド中の1フレームを拾うことがあるので保険。
        if (skill == null)
            return;

        float remaining = skill.CooldownRemainingSeconds;
        float total = Mathf.Max(0.01f, skill.CooldownTotalSeconds);
        bool onCooldown = remaining > 0.001f;

        // クールダウン明けの一瞬だけ光らせる。「今使える」を絵で伝える。
        if (wasOnCooldown && !onCooldown)
            StartFlash(readyFlashSeconds, readyPopScale);
        wasOnCooldown = onCooldown;

        if (!Mathf.Approximately(remaining, lastRemaining))
        {
            lastRemaining = remaining;
            ApplyCooldownFill(onCooldown ? Mathf.Clamp01(remaining / total) : 0f);
        }

        int shownSeconds = onCooldown ? Mathf.CeilToInt(remaining) : 0;
        if (shownSeconds != lastShownSeconds)
        {
            lastShownSeconds = shownSeconds;
            if (secondsLabel != null)
                secondsLabel.text = onCooldown ? shownSeconds.ToString() : string.Empty;
        }

        SetReadyTint(!onCooldown);
        TickReadyFlash();
    }

    /// <summary>スキル未接続で表示だけしておくときの見た目。</summary>
    void ShowIdleState()
    {
        ApplyCooldownFill(0f);
        if (secondsLabel != null && secondsLabel.text.Length > 0)
            secondsLabel.text = string.Empty;
        SetReadyTint(true);
    }

    void SetReadyTint(bool ready)
    {
        Color border = ready ? borderReadyColor : borderCooldownColor;
        Color icon = ready ? iconReadyColor : iconCooldownColor;

        // 揺れている間は枠を「無理」の色に寄せる。動きだけより理由が伝わる。
        float whiff = whiffShake.Intensity01;
        if (whiff > 0f)
            border = Color.Lerp(border, whiffTintColor, whiff);

        if (borderImage != null)
            borderImage.color = border;

        if (iconImage != null)
            iconImage.color = icon;
    }

    /// <summary>「押したが出なかった」の揺れ。位置だけを動かす。</summary>
    void TickWhiff()
    {
        if (rootRect == null)
            return;

        Vector2 offset = whiffShake.Tick(Time.unscaledDeltaTime);
        Vector2 target = restAnchoredPosition + offset;
        if (rootRect.anchoredPosition != target)
            rootRect.anchoredPosition = target;
    }

    void ApplyCooldownFill(float fill)
    {
        if (cooldownOverlay == null)
            return;

        if (appliedStyle != cooldownStyle)
        {
            appliedStyle = cooldownStyle;
            ApplyCooldownStyle();
        }

        if (fill <= 0f)
        {
            cooldownOverlay.enabled = false;
            cooldownOverlay.fillAmount = 0f;
            return;
        }

        cooldownOverlay.enabled = true;
        cooldownOverlay.fillAmount = fill;
    }

    /// <summary>覆いの塗り方。時計回りの扇形か、上へしまわれる黒か。</summary>
    void ApplyCooldownStyle()
    {
        if (cooldownOverlay == null)
            return;

        cooldownOverlay.type = Image.Type.Filled;
        cooldownOverlay.preserveAspect = false;

        // sprite が null だと Image.Type.Filled が無視されてただの四角になる。
        if (cooldownOverlay.sprite == null)
            cooldownOverlay.sprite = UiSolidSprite.Get();

        if (cooldownStyle == CooldownStyle.RadialClock)
        {
            cooldownOverlay.fillMethod = Image.FillMethod.Radial360;
            cooldownOverlay.fillOrigin = (int)Image.Origin360.Top;
            // false で「12時から時計回りに開いていく」＝一般的なクールダウンの向き。
            cooldownOverlay.fillClockwise = false;
            return;
        }

        cooldownOverlay.fillMethod = Image.FillMethod.Vertical;
        cooldownOverlay.fillOrigin = (int)Image.OriginVertical.Top;
    }

    void TickReadyFlash()
    {
        if (rootRect == null)
            return;

        if (flashTimer <= 0f)
        {
            if (readyFlash != null && readyFlash.enabled)
                readyFlash.enabled = false;
            if (rootRect.localScale != Vector3.one)
                rootRect.localScale = Vector3.one;
            return;
        }

        flashTimer -= Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(flashDuration > 0f ? flashTimer / flashDuration : 0f);

        if (readyFlash != null)
        {
            readyFlash.enabled = true;
            readyFlash.color = new Color(1f, 1f, 1f, 0.65f * t);
        }

        // 立ち上がりは瞬間、戻りはゆっくり。Sin だと山が真ん中に来て
        // 「膨らんでから縮んだ」に見え、着弾の瞬間が絵に出ない。
        float pop = 1f + (flashPeakScale - 1f) * t * t;
        rootRect.localScale = new Vector3(pop, pop, 1f);
    }

    /// <summary>
    /// GameObject を非アクティブにすると Update が止まって戻らないので、
    /// 表示の ON/OFF は CanvasGroup の alpha でやる。
    /// </summary>
    void SetVisible(bool visible)
    {
        if (canvasGroup == null)
            return;

        float target = visible ? 1f : 0f;
        if (!Mathf.Approximately(canvasGroup.alpha, target))
            canvasGroup.alpha = target;
    }

    void WarnAboutMissingSkillOnce()
    {
        missingSkillSeconds += Time.unscaledDeltaTime;
        if (missingSkillSeconds <= 5f || missingSkillWarned)
            return;

        missingSkillWarned = true;
        Debug.LogWarning(
            "[PlayerDimDecoyCooldownHud] PlayerDrainHoleSkill も PlayerDimDecoySkill も見つかりません。"
            + " どちらかが Player に付いているか確認してください（メニュー DIMAZE/DIM Decoy から追加できます）。",
            this);
    }
}
