using System.Collections;
#if UNITY_EDITOR
using UnityEditor;
#endif
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Move モード中、画面右下（半分見切れ）の回転式スキルホットバー。
/// 選択中スキルは常に左、上下（↑↓キー／十字上下）で切替。
/// 切替のヒントも上下の絵にする（以前は右矢印キーだったが、実際の入力は上下なので嘘になっていた）。
/// 座標は Prefab 手置き。スロットの幅・高さだけ実行時に統一する。
///
/// <b>ホイールの軸（<see cref="hubRoot"/>）にはドレインホールの枠が乗る。</b>
/// 奪ったスキルはドレインホールで吸った結果なので、「吸う物」と「吸った物」を
/// 同じ場所に置き、R で吸う → V で撃つ を一目で繋げる。
/// 軸は回転させず、位置だけホイールに追従させる（渦が回るとアイコンが読めない）。
/// </summary>
[DisallowMultipleComponent]
[ExecuteAlways]
public sealed class PlayerSkillHotbarHud : MonoBehaviour
{
    const float BindTimeoutSeconds = 12f;

    enum WheelSlotKind
    {
        Left = 0,
        Top = 1,
        Right = 2,
        Bottom = 3,
    }

    [System.Serializable]
    sealed class WheelSlotView
    {
        public WheelSlotKind kind;
        public RectTransform root;
        public Image frameImage;
        public Image iconImage;
        public Image cooldownOverlay;
        public TextMeshProUGUI keyLabel;
        public TextMeshProUGUI partLabel;
        public CanvasGroup canvasGroup;
    }

    [Header("Prefab 参照")]
    [SerializeField] RectTransform wheelRoot;
    [SerializeField] CanvasGroup rootCanvasGroup;
    [SerializeField] WheelSlotView wheelSlotLeft = new() { kind = WheelSlotKind.Left };
    [SerializeField] WheelSlotView wheelSlotTop = new() { kind = WheelSlotKind.Top };
    [SerializeField] WheelSlotView wheelSlotRight = new() { kind = WheelSlotKind.Right };
    [SerializeField] WheelSlotView wheelSlotBottom = new() { kind = WheelSlotKind.Bottom };

    [Header("スロット")]
    [SerializeField, Min(16f)] float slotSize = 174f;

    [Header("ホイールの軸（ドレインホール）")]
    [Tooltip("ホイール中心に置く枠（PlayerDimDecoyCooldownHud を子に持つ）。\n"
        + "回転はさせず、位置だけ WheelRoot に毎回合わせる。未設定なら何もしない。")]
    [SerializeField] RectTransform hubRoot;

    [Tooltip("ON: 回転中にホイールが広がるとき、軸も一緒に大きくする。\n"
        + "OFF（既定）: 軸は同じ大きさのまま、周りの枠だけが広がる。")]
    [SerializeField] bool hubFollowsWheelScale;

    [Header("キー表記（グリフ）")]
    [Tooltip("選択中の枠に出す発動ボタン（キーボード V / パッド △）。スロットの単位（174 基準）。\n"
        + "チュートリアルのカードと同じ InputGlyphChip で描く。パッドのフェイスボタンは位置図になる。")]
    [SerializeField] Vector2 keycapAnchor = new(0f, 0f);
    [SerializeField] Vector2 keycapOffset = new(10f, 10f);
    [SerializeField, Min(8f)] float keycapHeight = 84f;

    [Tooltip("発動に使う InputAction。割り当てを変えたら表示もついてくる。")]
    [SerializeField] string castActionPath = "Player/Skill1";

    [Header("空き枠")]
    [Tooltip("空いている枠に薄く敷く絵。空なら手続き生成の同心円（渦の印）を使う。\n"
        + "灰色の四角のままだと「未実装」に見える。渦の印なら「吸えばここが埋まる」と読める。")]
    [SerializeField] Sprite emptySlotSprite;

    // 枠は UiTheme のスロット絵を差し替えて表す（真鍮・暗／選択中は明るい真鍮）。
    // 絵に色が焼き込んであるので Image.color は白を基準に、揺れ・奪取の色だけ混ぜる。
    static Color emptyIconColor => UiTheme.WithAlpha(UiTheme.BrassDim, 0.55f);
    static Color assignedIconColor => Color.white;
    static Color frameColor => Color.white;
    static Color selectedFrameColor => Color.white;
    static Color cooldownOverlayColor => UiTheme.WithAlpha(UiTheme.Ink, 0.78f);

    [Header("見た目")]
    [SerializeField, Range(0.05f, 1f)] float inactiveSlotAlpha = 0.32f;
    [SerializeField, Min(1f)] float selectedSlotScale = 1.12f;
    [SerializeField, Range(0.05f, 1f)] float hiddenMoveModeAlpha = 0f;
    [SerializeField] float fadeSpeed = 12f;

    // ジャスト奪取直後、スロー中に光らせる枠の色。
    static Color stolenGlowColor => UiTheme.BrassLight;

    [Header("奪取ハイライト（スロー中）")]
    [Tooltip("光っている間の枠の拡大率（選択枠の倍率に上乗せ）。")]
    [SerializeField, Min(1f)] float stolenGlowScale = 1.22f;
    [Tooltip("1秒あたりの明滅回数。")]
    [SerializeField, Min(0.1f)] float stolenGlowPulsesPerSecond = 3.2f;
    [Tooltip("奪取からスロー開始までの待ち猶予（秒・実時間）。この間も光らせ続ける。")]
    [SerializeField, Min(0f)] float stolenGlowGraceSeconds = 0.6f;

    [Header("最初の 1 回を撃つまで光らせる（2026-10-20）")]
    [Tooltip("ON: スキルを奪ってから 1 回撃つまで、選択枠と発動キーをゆっくり光らせる。初見の人がスキルを使おうとしなかったため。OFF で前のまま。")]
    [SerializeField] bool nudgeUntilFirstCast = true;
    [Tooltip("1 秒あたりの明滅回数。奪った直後の光（stolenGlowPulsesPerSecond）より遅く、落ち着いて。")]
    [SerializeField, Min(0.1f)] float nudgePulsesPerSecond = 1.1f;
    [Tooltip("光っている間の枠の拡大率（選択枠の倍率に上乗せ）。")]
    [SerializeField, Min(1f)] float nudgeSlotScale = 1.07f;
    [Tooltip("光っている間の発動キーの拡大率。")]
    [SerializeField, Min(1f)] float nudgeGlyphScale = 1.22f;
    [Tooltip("枠の色をどこまで金に寄せるか。")]
    [SerializeField, Range(0f, 1f)] float nudgeTint = 0.85f;
    bool _nudging;

    [Header("回転アニメ")]
    [SerializeField, Min(0.05f)] float rotationDuration = 0.45f;
    [SerializeField, Range(0.35f, 1f)] float postRotationWheelScale = 0.62f;
    [SerializeField] float postRotationDriftX = -18f;
    [SerializeField, Min(0.05f)] float postRotationSettleDuration = 0.42f;

    [Header("切替ヒント")]
    [SerializeField] Sprite wheelCycleHintSprite;
    [SerializeField] Sprite gamepadWheelCycleHintSprite;
    [SerializeField] Image wheelCycleHintImage;
    [SerializeField, Min(16f)] float wheelCycleHintSize = 80f;
    [SerializeField] float wheelCycleHintGap = 4f;

    [Header("押したが出なかったとき（スカッ）")]
    [Tooltip("クールダウン中・中身なしで発動キーを押したとき、選択中の枠を小さく揺らす。")]
    [SerializeField] UiWhiffShake whiffShake = new();

    // 揺れている間に枠へ混ぜる色。
    static Color whiffTintColor => UiTheme.Danger;

    [Tooltip("スカッたときログに理由を出す。")]
    [SerializeField] bool logWhiffReason;

    [Header("デバッグ")]
    [SerializeField] bool logWheelChanges = true;

    PlayerSkillRegistry registry;
    Coroutine bindRoutine;
    Coroutine rotateRoutine;
    bool bindWarningLogged;
    bool layoutWarningLogged;
    WheelSlotView[] wheelSlots;
    int lastVisualStep = -1;
    float displayedRootAlpha = 1f;
    float wheelRotationZ;
    bool slotPartsVerified;
    bool startupLogged;
    bool wheelRootRestCached;
    Vector2 wheelRootRestAnchoredPosition;
    float displayedWheelLayoutScale = 1f;
    float displayedWheelDriftX;
    bool wheelLayoutInitialized;
    AudioSource wheelRotateAudioSource;

    void Awake()
    {
        CacheSlotArray();
        CacheWheelRootRestPose();
        if (Application.isPlaying)
        {
            VerifySlotParts(force: true);
            ApplyWheelSettledLayout();
        }
    }

    void Start()
    {
        if (!Application.isPlaying || startupLogged)
            return;

        startupLogged = true;
        Debug.LogWarning(
            $"[PlayerSkillHotbarHud] 起動 wheelRoot={(wheelRoot != null ? wheelRoot.name : "null")}"
            + $" logWheelChanges={logWheelChanges}",
            this);
    }

    void OnEnable()
    {
        CacheSlotArray();
        CacheWheelRootRestPose();

        if (!Application.isPlaying)
            return;

        VerifySlotParts(force: true);

        PlayerSkillRegistry.SkillsChanged += OnSkillsChanged;
        GameSettings.InteractionInputDeviceChanged += OnDeviceChanged;
        if (bindRoutine != null)
            StopCoroutine(bindRoutine);
        bindRoutine = StartCoroutine(BindWhenRegistryReady());
    }

    void OnDisable()
    {
        if (Application.isPlaying)
        {
            PlayerSkillRegistry.SkillsChanged -= OnSkillsChanged;
            GameSettings.InteractionInputDeviceChanged -= OnDeviceChanged;

            if (bindRoutine != null)
            {
                StopCoroutine(bindRoutine);
                bindRoutine = null;
            }

            if (rotateRoutine != null)
            {
                StopCoroutine(rotateRoutine);
                rotateRoutine = null;
            }

            StopWheelRotationAudio();
        }
    }

    void OnDeviceChanged(GameSettings.InteractionInputDevice _)
    {
        RebuildCastGlyph();
        RefreshAll(immediate: false);
    }

    // ------------------------------------------------ 発動ボタンのグリフ

    const string CastGlyphHostName = "CastGlyph";
    RectTransform castGlyphHost;
    string castGlyphKeyApplied;
    bool castGlyphPadApplied;
    GamepadGlyphStyle.Family castGlyphStyleApplied;

    /// <summary>
    /// 選択中の枠（常に左）に発動ボタンを描く。デバイスか割り当てが変わったときだけ作り直す。
    /// 選択枠は回転後も必ず Left なので、置き場は WheelLeft に1つだけ持てばよい。
    /// </summary>
    void RebuildCastGlyph(bool force = true)
    {
        if (!Application.isPlaying || wheelSlotLeft?.root == null)
            return;

        castGlyphHost = ActionGlyph.EnsureHost(wheelSlotLeft.root, CastGlyphHostName, keycapAnchor, keycapOffset);

        bool pad = ActionGlyph.IsPad;
        string key = ActionGlyph.ResolveGlyphKey(castActionPath, pad, pad ? "Y" : "V");
        if (!force && key == castGlyphKeyApplied && pad == castGlyphPadApplied && GamepadGlyphStyle.Current == castGlyphStyleApplied && castGlyphHost.childCount > 0)
            return;

        castGlyphKeyApplied = key;
        castGlyphPadApplied = pad;
        castGlyphStyleApplied = GamepadGlyphStyle.Current;
        ActionGlyph.Rebuild(castGlyphHost, key, pad, keycapHeight, ResolveGlyphFont());
        castGlyphHost.SetAsLastSibling();
    }

    // ------------------------------------------------ 切り替えキーのグリフ（キーボード）
    //
    // パッドは十字上下の絵（gamepadWheelCycleHintSprite）のまま。
    // キーボードは割り当て（Player/SkillWheelNext）を読んで、発動キーと同じキャップで描く。
    // 以前は ↑↓ の絵を固定で出していたので、割り当てを E に変えても表示が ↑↓ のままだった（2026-10-08）。

    const string CycleGlyphHostName = "CycleGlyph";
    [Tooltip("スキルを次へ送る InputAction。キーボードのときはこの割り当てを選択枠の左に描く。")]
    [SerializeField] string cycleActionPath = "Player/SkillWheelNext";
    [SerializeField, Min(8f)] float cycleKeycapHeight = 64f;
    RectTransform cycleGlyphHost;
    string cycleGlyphKeyApplied;
    float cycleGlyphWidth;

    void UpdateCycleGlyph(bool show)
    {
        if (!Application.isPlaying || wheelSlotLeft?.root == null)
            return;

        if (cycleGlyphHost == null)
            cycleGlyphHost = ActionGlyph.EnsureHost(wheelSlotLeft.root, CycleGlyphHostName, new Vector2(0f, 0.5f), Vector2.zero);
        if (cycleGlyphHost == null)
            return;

        if (cycleGlyphHost.gameObject.activeSelf != show)
            cycleGlyphHost.gameObject.SetActive(show);
        if (!show)
            return;

        string key = ActionGlyph.ResolveGlyphKey(cycleActionPath, false, "E");
        if (key != cycleGlyphKeyApplied || cycleGlyphHost.childCount == 0)
        {
            cycleGlyphKeyApplied = key;
            cycleGlyphWidth = ActionGlyph.Rebuild(cycleGlyphHost, key, false, cycleKeycapHeight, ResolveGlyphFont());
        }

        // 枠の左端の外側に、右端をそろえて置く（↑↓ の絵と同じ場所）。
        cycleGlyphHost.anchoredPosition = new Vector2(-wheelCycleHintGap - cycleGlyphWidth * 0.5f, 0f);
        cycleGlyphHost.SetAsLastSibling();
    }

    TMP_FontAsset ResolveGlyphFont()
    {
        for (int i = 0; wheelSlots != null && i < wheelSlots.Length; i++)
        {
            TextMeshProUGUI label = wheelSlots[i]?.keyLabel;
            if (label != null && label.font != null)
                return label.font;
        }

        return TMP_Settings.defaultFontAsset;
    }
    void Update()
    {
        if (!Application.isPlaying)
            return;

        if (registry == null)
        {
            registry = PlayerSkillRegistry.FindPlayerInstance();

            // 接続待ち（BindWhenRegistryReady）が時間切れになった後でプレイヤーが出来た場合も、ホイールの中身を描き直す。
            // 再開でダンジョンを作る間は時間切れになりやすく、スキルは持っているのにホイールが空に見えていた（2026-09-16）。
            if (registry != null && bindRoutine == null)
            {
                lastVisualStep = registry.WheelVisualStep;
                RefreshAll(immediate: true);
            }
        }

        UpdateVisibility();
        UpdateWheelCycleHintVisibility();
        // キー設定で割り当てが変わったときに追従する。変化が無ければ作り直さない。
        if ((Time.frameCount & 15) == 0)
            RebuildCastGlyph(force: false);
        TryHandleWheelInput();
        UpdateCooldownOverlays();
        UpdateStolenSkillGlow();
        UpdateFirstCastNudge();
        if ((Time.frameCount & 7) == 0) UpdateSpellEaterBadges();
        TryHandleWhiff();
        TickWhiff();
    }

    // ------------------------------------------------ スカッ（押したが出なかった）

    bool whiffRestCached;
    Vector2 whiffRestAnchoredPosition;
    bool whiffTintApplied;

    /// <summary>
    /// 発動キーを押したのに出せなかったら、選択中の枠を揺らす。
    ///
    /// 発動側のスクリプトには触らず、ここで同じ判定関数
    /// （<see cref="PlayerSkillRegistry.CheckCanCastSkill"/>）を見るだけにしてある。
    /// </summary>
    void TryHandleWhiff()
    {
        if (!PlayerSkillInputUtility.WasSkill1PressedThisFrame())
            return;

        // HUD が出ていないときは何も返さない（インベントリ中など）。
        if (!ShouldShowHud())
            return;

        string reason = ResolveWhiffReason();
        if (reason == null)
            return;

        whiffShake.Play();
        if (logWhiffReason)
            LogWheel($"スカッ: {reason}");
    }

    /// <summary>出せない理由。出せるなら null。</summary>
    string ResolveWhiffReason()
    {
        if (registry == null)
            return "PlayerSkillRegistry 未接続";

        if (registry.GetWheelSkillCount() <= 0)
            return "スキルを1つも持っていない";

        PlayerSkillDefinition selected = registry.GetWheelSkillAt(registry.SelectedWheelIndex);
        if (selected == null)
            return "選択中の枠が空";

        PlayerSkillUseCheckResult check = registry.CheckCanCastSkill(selected);
        return check.CanUse ? null : check.Reason;
    }

    void TickWhiff()
    {
        RectTransform slotRoot = wheelSlotLeft?.root;
        if (slotRoot == null)
            return;

        if (!whiffRestCached)
        {
            whiffRestCached = true;
            whiffRestAnchoredPosition = slotRoot.anchoredPosition;
        }

        Vector2 offset = whiffShake.Tick(Time.unscaledDeltaTime);
        Vector2 target = whiffRestAnchoredPosition + offset;
        if (slotRoot.anchoredPosition != target)
            slotRoot.anchoredPosition = target;

        // 揺れている間だけ枠を「無理」の色に寄せる。
        float intensity = whiffShake.Intensity01;
        if (wheelSlotLeft.frameImage == null)
            return;

        if (intensity > 0f)
        {
            whiffTintApplied = true;
            wheelSlotLeft.frameImage.color =
                Color.Lerp(selectedFrameColor, whiffTintColor, intensity);
        }
        else if (whiffTintApplied)
        {
            // 揺れ終わりに必ず元の色へ戻す（戻し忘れで赤いままにならないように）。
            whiffTintApplied = false;
            wheelSlotLeft.frameImage.color = selectedFrameColor;
        }
    }

    // ------------------------------------------------ 奪取ハイライト（スロー中）

    static int stolenGlowSkillSlotIndex = -1;
    static bool stolenGlowRequested;
    static bool stolenGlowSawSlowdown;
    static float stolenGlowGraceUntilUnscaled;

    /// <summary>
    /// ジャスト奪取が成立した枠を、ワールドスロー中ハイライトする。
    /// 奪取時点ではまだスローが始まっていない（回避モーション終了後に始まる）ため、
    /// スローが立ち上がるまでは猶予時間ぶん光らせ続ける。
    /// </summary>
    public static void BeginStolenSkillGlow(int skillSlotIndex)
    {
        if (skillSlotIndex < 0 || skillSlotIndex >= 4)
            return;

        stolenGlowSkillSlotIndex = skillSlotIndex;
        stolenGlowRequested = true;
        stolenGlowSawSlowdown = false;

        PlayerSkillHotbarHud hud = FindActiveInstance();
        float grace = hud != null ? hud.stolenGlowGraceSeconds : 0.6f;
        stolenGlowGraceUntilUnscaled = Time.unscaledTime + grace;
    }

    public static void EndStolenSkillGlow()
    {
        stolenGlowRequested = false;
        stolenGlowSawSlowdown = false;
        stolenGlowSkillSlotIndex = -1;
    }

    bool ShouldGlowStolenSkill()
    {
        if (!stolenGlowRequested || stolenGlowSkillSlotIndex < 0)
            return false;

        if (PlayerAbsorbState.IsWorldSlowdownActive)
        {
            stolenGlowSawSlowdown = true;
            return true;
        }

        // 一度スローに入ってから抜けた → 演出終了
        if (stolenGlowSawSlowdown)
            return false;

        // まだスローが始まっていない → 猶予のあいだは光らせ続ける
        return Time.unscaledTime < stolenGlowGraceUntilUnscaled;
    }

    // ── スペルイーターの印（2026-11-14）──
    // 二輪咲き（同じ魔法陣を 2 回食べた魔法）は「×2」、満腹（吸って貯めた弾）は選んでいる魔法に「+n」
    readonly System.Collections.Generic.Dictionary<WheelSlotView, TextMeshProUGUI> _eaterBadges = new System.Collections.Generic.Dictionary<WheelSlotView, TextMeshProUGUI>();
    void UpdateSpellEaterBadges()
    {
        if (wheelSlots == null || registry == null || !SpellEaterMinimalRules.Enabled) return;
        int count = registry.GetWheelSkillCount();
        int sel = registry.SelectedWheelIndex;
        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null) continue;
            bool selected = i == (int)WheelSlotKind.Left;
            PlayerSkillDefinition skill = null;
            if (count > 0 && (selected || i < count)) skill = registry.GetWheelSkillAt(selected ? sel : (sel + i) % count);
            bool twin = skill != null && SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Buds) && SpellEaterGrowth.IsTwin(skill.skillId);
            int extra = selected && skill != null ? PlayerDrainHoleSkill.SatiatedShots : 0;
            string txt = (twin ? "<color=#F2C14E>×2</color>" : "") + (extra > 0 ? (twin ? " " : "") + "<color=#7FE3FF>+" + extra + "</color>" : "");
            if (!_eaterBadges.TryGetValue(slot, out TextMeshProUGUI b) || b == null)
            {
                if (txt.Length == 0) continue;
                var go = new GameObject("SpellEaterBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                go.transform.SetParent(slot.root, false);
                b = go.GetComponent<TextMeshProUGUI>();
                var rt = b.rectTransform; rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(1f, 1f);
                rt.anchoredPosition = new Vector2(-8f, -6f); rt.sizeDelta = new Vector2(140f, 44f);
                b.fontSize = 32f; b.fontStyle = FontStyles.Bold; b.alignment = TextAlignmentOptions.TopRight; b.raycastTarget = false;
                if (slot.keyLabel != null && slot.keyLabel.font != null) b.font = slot.keyLabel.font;
                _eaterBadges[slot] = b;
            }
            b.text = txt;
            b.enabled = txt.Length > 0;
        }
    }

    void UpdateStolenSkillGlow()
    {
        if (!stolenGlowRequested)
            return;

        if (!ShouldGlowStolenSkill())
        {
            EndStolenSkillGlow();
            RefreshAll(immediate: true);
            return;
        }

        if (!TryResolveVisualSlotForSkillIndex(stolenGlowSkillSlotIndex, out WheelSlotView view))
            return;

        // 0→1→0 の三角波。timeScale に影響されないよう実時間で刻む。
        float phase = Time.unscaledTime * stolenGlowPulsesPerSecond;
        float pulse = Mathf.PingPong(phase, 1f);
        pulse = pulse * pulse * (3f - 2f * pulse);

        bool selected = view.kind == WheelSlotKind.Left;
        Color baseFrame = selected ? selectedFrameColor : frameColor;

        if (view.frameImage != null)
            view.frameImage.color = Color.Lerp(baseFrame, stolenGlowColor, pulse);

        if (view.canvasGroup != null)
            view.canvasGroup.alpha = 1f;

        if (view.iconImage != null)
            view.iconImage.color = Color.Lerp(assignedIconColor, stolenGlowColor, pulse * 0.65f);

        if (view.root != null)
        {
            float baseScale = selected ? selectedSlotScale : 1f;
            view.root.localScale = Vector3.one * Mathf.Lerp(baseScale, baseScale * stolenGlowScale, pulse);
        }
    }

    /// <summary>
    /// 奪ったスキルを 1 回も撃っていない間、選択枠と発動キー（V）をゆっくり光らせる（2026-10-20）。
    /// 奪った直後のスロー中の光・回転中・空振りの揺れの間は邪魔しない。
    /// </summary>
    void UpdateFirstCastNudge()
    {
        bool want = nudgeUntilFirstCast
            && registry != null
            && !stolenGlowRequested
            && rotateRoutine == null
            && whiffShake.Intensity01 <= 0f
            && registry.GetSelectedWheelSkill() != null
            && GameplayGuideDirector.ShouldNudgeStolenSkill();

        if (!want)
        {
            if (_nudging)
            {
                _nudging = false;
                if (castGlyphHost != null)
                    castGlyphHost.localScale = Vector3.one;
                if (rotateRoutine == null && !stolenGlowRequested)
                    RefreshAll(immediate: true);
            }
            return;
        }

        _nudging = true;
        float pulse = Mathf.PingPong(Time.unscaledTime * nudgePulsesPerSecond, 1f);
        pulse = pulse * pulse * (3f - 2f * pulse);

        if (wheelSlotLeft?.frameImage != null)
            wheelSlotLeft.frameImage.color = Color.Lerp(selectedFrameColor, stolenGlowColor, pulse * nudgeTint);
        if (wheelSlotLeft?.root != null)
            wheelSlotLeft.root.localScale = Vector3.one * selectedSlotScale * Mathf.Lerp(1f, nudgeSlotScale, pulse);
        if (castGlyphHost != null)
            castGlyphHost.localScale = Vector3.one * Mathf.Lerp(1f, nudgeGlyphScale, pulse);
    }

    /// <summary>レジストリ枠 index が、今のホイール表示でどのスロットに乗っているか。</summary>
    bool TryResolveVisualSlotForSkillIndex(int skillSlotIndex, out WheelSlotView view)
    {
        view = null;

        if (skillSlotIndex < 0 || skillSlotIndex >= 4)
            return false;

        if (wheelSlots == null)
            CacheSlotArray();

        int selected = registry != null ? registry.SelectedWheelIndex : 0;
        int visualOffset = (skillSlotIndex - selected + 4) % 4;
        if (visualOffset < 0 || visualOffset >= wheelSlots.Length)
            return false;

        view = wheelSlots[visualOffset];
        return view?.root != null && view.root.gameObject.activeSelf;
    }

    void TryHandleWheelInput()
    {
        bool next = WasCycleNextPressedThisFrame();
        bool prev = !next && WasCyclePrevPressedThisFrame();

        if (!next && !prev)
            return;

        if (registry == null)
        {
            LogWheel("PlayerSkillRegistry 未接続！Player 未スポーン？");
            return;
        }

        if (!CanCycleWheel(out string blockReason))
        {
            LogWheel($"回転ブロック: {blockReason}");
            return;
        }

        bool chaining = rotateRoutine != null;
        if (chaining)
            CompleteWheelRotationInstantly(prepareForNextSpin: true);

        int beforeStep = registry.WheelVisualStep;
        if (next)
        {
            registry.CycleWheelNext();
            LogWheel($"CycleWheelNext visualStep {beforeStep} -> {registry.WheelVisualStep} chain={chaining}");
        }
        else
        {
            registry.CycleWheelPrev();
            LogWheel($"CycleWheelPrev visualStep {beforeStep} -> {registry.WheelVisualStep} chain={chaining}");
        }
    }

    static bool WasCycleNextPressedThisFrame()
    {
        InputActionAsset asset = InputSystem.actions;
        if (asset != null)
        {
            InputAction action = asset.FindAction("Player/SkillWheelNext", false);
            if (action != null && action.WasPressedThisFrame())
                return true;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.downArrowKey.wasPressedThisFrame)
            return true;

        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.dpad.down.wasPressedThisFrame;
    }

    static bool WasCyclePrevPressedThisFrame()
    {
        InputActionAsset asset = InputSystem.actions;
        if (asset != null)
        {
            InputAction action = asset.FindAction("Player/SkillWheelPrev", false);
            if (action != null && action.WasPressedThisFrame())
                return true;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.upArrowKey.wasPressedThisFrame)
            return true;

        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.dpad.up.wasPressedThisFrame;
    }

    bool CanCycleWheel(out string blockReason)
    {
        if (registry == null || !registry.isActiveAndEnabled)
        {
            blockReason = registry == null
                ? "PlayerSkillRegistry が null"
                : "PlayerSkillRegistry が無効";
            return false;
        }

        if (!UiCursorPolicy.IsMoveMode)
        {
            blockReason = "Move モードではない";
            return false;
        }

        if (PlayerInputModeState.IsCinematicBlockActive)
        {
            blockReason = "シネマティック中";
            return false;
        }

        if (ItemBoxUI.IsInventoryOpen)
        {
            blockReason = "インベントリ開き中";
            return false;
        }

        if (PlayerGameplayGates.SkillLocomotionLockActive)
        {
            blockReason = "SkillLocomotionLockActive";
            return false;
        }

        blockReason = null;
        return true;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        CacheSlotArray();
    }
#endif

    void CacheSlotArray() =>
        wheelSlots = new[] { wheelSlotLeft, wheelSlotTop, wheelSlotRight, wheelSlotBottom };

    void OnSkillsChanged()
    {
        LogWheel($"SkillsChanged 受信 registry={(registry != null ? registry.name : "null")} visualStep={(registry != null ? registry.WheelVisualStep : -1)} rotateRoutine={(rotateRoutine != null ? "再生中" : "なし")}");
        RefreshAll(immediate: false);
    }

    IEnumerator BindWhenRegistryReady()
    {
        if (!ValidateLayout(logWarning: true))
            yield break;

        float deadline = Time.unscaledTime + BindTimeoutSeconds;
        while (registry == null && Time.unscaledTime < deadline)
        {
            registry = PlayerSkillRegistry.FindPlayerInstance();
            if (registry != null)
                break;
            yield return null;
        }

        bindRoutine = null;

        if (registry == null && !bindWarningLogged && !EditorSceneDebugMode.SuppressOptionalUiWarnings)
        {
            bindWarningLogged = true;
            Debug.LogWarning(
                "[PlayerSkillHotbarHud] PlayerSkillRegistry が見つかりません。",
                this);
        }

        lastVisualStep = registry != null ? registry.WheelVisualStep : -1;
        LogWheel($"Registry 接続完了 registry={(registry != null ? registry.name : "null")} lastVisualStep={lastVisualStep} wheelRoot={(wheelRoot != null ? wheelRoot.name : "null")}");
        RefreshAll(immediate: true);
    }

    bool ValidateLayout(bool logWarning)
    {
        CacheSlotArray();

        if (wheelRoot == null || rootCanvasGroup == null)
        {
            if (logWarning && !layoutWarningLogged)
            {
                layoutWarningLogged = true;
                Debug.LogError(
                    "[PlayerSkillHotbarHud] wheelRoot / rootCanvasGroup が未設定です。"
                    + " Main Canvas の PlayerSkillHotbarHud を Prefab 手置きしてください。",
                    this);
            }

            return false;
        }

        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null)
            {
                if (logWarning && !layoutWarningLogged)
                {
                    layoutWarningLogged = true;
                    Debug.LogError(
                        "[PlayerSkillHotbarHud] スキルスロット参照が未設定です。"
                        + " WheelLeft / Top / Right / Bottom を Inspector で割り当ててください。",
                        this);
                }

                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Prefab の作りが実行時の想定と合っているか確かめるだけ。位置・大きさ・並び順は書き換えない。
    ///
    /// ここで毎回整形すると、Inspector でいじった値が起動と同時に消えて
    /// 「エディタで見た絵」と「実際に出る絵」が食い違う。整形はエディタ時に一度だけ
    /// （歯車メニュー →「実行前に整える」= <see cref="BakeLayout"/>）。
    /// 実行時は、足りない部品を声を上げて補うだけにする。
    /// </summary>
    void VerifySlotParts(bool force)
    {
        if (!force && slotPartsVerified)
            return;

        if (wheelSlots == null)
            CacheSlotArray();

        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null)
                continue;

            ResolveSlotPartsFromChildren(slot);

            if (slot.partLabel == null)
            {
                WarnMissingPart($"{slot.root.name}/{PartLabelName}", slot.root);
                slot.partLabel = CreatePartLabel(slot.root, runtimeFallback: true);
            }

            if (slot.cooldownOverlay == null)
            {
                WarnMissingPart($"{slot.root.name}/{CooldownOverlayName}", slot.root);
                slot.cooldownOverlay = CreateCooldownOverlay(slot, runtimeFallback: true);
            }

            ResetCooldownOverlayState(slot.cooldownOverlay);

            // 文字の刻印は使わない（発動ボタンはグリフで描く）。Prefab 側も空にしてあるが、
            // 整える前の Prefab から来た場合のために一度だけ消す。
            if (slot.keyLabel != null && slot.keyLabel.text.Length > 0)
                slot.keyLabel.text = string.Empty;
        }

        if (wheelCycleHintImage == null && wheelSlotLeft?.root != null)
        {
            Transform found = wheelSlotLeft.root.Find(WheelCycleHintName);
            wheelCycleHintImage = found != null ? found.GetComponent<Image>() : null;

            if (wheelCycleHintImage == null)
            {
                WarnMissingPart($"{wheelSlotLeft.root.name}/{WheelCycleHintName}", wheelSlotLeft.root);
                wheelCycleHintImage = CreateWheelCycleHint(runtimeFallback: true);
                ApplyWheelCycleHintLayout();
            }
        }

        ResolveWheelCycleHintSprite();
        ApplyWheelCycleHintSprite();
        RebuildCastGlyph(force: false);

        if (wheelRoot != null && rotateRoutine == null)
        {
            wheelRoot.localRotation = Quaternion.identity;
            wheelRotationZ = 0f;
        }

        slotPartsVerified = true;
    }

    void LogWheel(string message)
    {
        if (!logWheelChanges || !Application.isPlaying)
            return;

        Debug.LogWarning($"[PlayerSkillHotbarHud] {message}", this);
    }

    static void EnsureStretchFill(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;
    }

    static void EnsureIconFill(RectTransform rect)
    {
        rect.anchorMin = new Vector2(0.1f, 0.1f);
        rect.anchorMax = new Vector2(0.9f, 0.9f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;
    }

    // ------------------------------------------------ 部品（Prefab に焼いてある前提）

    const string PartLabelName = "PartLabel";
    const string CooldownOverlayName = "CooldownOverlay";
    const string WheelCycleHintName = "WheelCycleHint";

    /// <summary>参照だけが外れている場合に、名前で子から拾い直す。作りはしない。</summary>
    void ResolveSlotPartsFromChildren(WheelSlotView slot)
    {
        if (slot?.root == null)
            return;

        if (slot.partLabel == null)
        {
            Transform found = slot.root.Find(PartLabelName);
            if (found != null)
                slot.partLabel = found.GetComponent<TextMeshProUGUI>();
        }

        if (slot.cooldownOverlay == null)
        {
            Transform found = slot.root.Find(CooldownOverlayName);
            if (found != null)
                slot.cooldownOverlay = found.GetComponent<Image>();
        }
        else if (slot.cooldownOverlay.transform.parent != slot.root)
        {
            // 別のスロットの覆いを掴んでいる＝参照の付け間違い。拾い直させる。
            slot.cooldownOverlay = null;
            ResolveSlotPartsFromChildren(slot);
        }
    }

    /// <summary>
    /// 部品が無いのは Prefab が壊れている印。黙って作ると気付けないので、必ず理由を出してから補う。
    /// 実行時に作ったものは保存されない（HideFlags.DontSave）。
    /// </summary>
    void WarnMissingPart(string partName, Object context)
    {
        Debug.LogError(
            $"[PlayerSkillHotbarHud] {partName} が Prefab にありません。実行時に仮で作りました（保存されません）。"
            + " Main Canvas.prefab の PlayerSkillHotbarHud を選び、歯車メニューの「実行前に整える」を実行してください。",
            context);
    }

    TextMeshProUGUI CreatePartLabel(Transform parent, bool runtimeFallback)
    {
        var labelGo = new GameObject(
            PartLabelName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI));
        labelGo.transform.SetParent(parent, false);
        if (runtimeFallback)
            MarkRuntimeUiObject(labelGo);

        TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
        ApplyPartLabelLayout(label);
        return label;
    }

    static void ApplyPartLabelLayout(TextMeshProUGUI label)
    {
        if (label == null)
            return;

        RectTransform rect = label.rectTransform;
        rect.anchorMin = new Vector2(0.1f, 0.75f);
        rect.anchorMax = new Vector2(0.9f, 0.95f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;

        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 12;
        label.fontSizeMax = 28;
        label.raycastTarget = false;
        UiTheme.StyleNumeric(label, UiTheme.TextStrong);
    }

    Image CreateCooldownOverlay(WheelSlotView slot, bool runtimeFallback)
    {
        var overlayGo = new GameObject(
            CooldownOverlayName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        overlayGo.transform.SetParent(slot.root, false);
        if (runtimeFallback)
            MarkRuntimeUiObject(overlayGo);

        Image overlay = overlayGo.GetComponent<Image>();
        ApplyCooldownOverlayLayout(overlay, slot.frameImage != null ? slot.frameImage.sprite : null);
        return overlay;
    }

    static void ApplyCooldownOverlayLayout(Image overlay, Sprite fallbackSprite)
    {
        if (overlay == null)
            return;

        EnsureIconFill(overlay.rectTransform);
        overlay.raycastTarget = false;
        overlay.color = cooldownOverlayColor;
        overlay.preserveAspect = false;
        overlay.type = Image.Type.Filled;
        overlay.fillMethod = Image.FillMethod.Vertical;
        overlay.fillOrigin = (int)Image.OriginVertical.Bottom;

        if (overlay.sprite == null)
            overlay.sprite = fallbackSprite;
    }

    /// <summary>覆いは「今どれだけ溜まっているか」だけが実行時の話。形と色は Prefab が持つ。</summary>
    static void ResetCooldownOverlayState(Image overlay)
    {
        if (overlay == null)
            return;

        overlay.fillAmount = 0f;
        overlay.enabled = false;
    }

    Image CreateWheelCycleHint(bool runtimeFallback)
    {
        var hintGo = new GameObject(
            WheelCycleHintName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        hintGo.transform.SetParent(wheelSlotLeft.root, false);
        if (runtimeFallback)
            MarkRuntimeUiObject(hintGo);

        return hintGo.GetComponent<Image>();
    }

    /// <summary>
    /// 切替ヒントの置き場と色。上下キーの絵は縦長なので、高さを揃えて幅は絵の縦横比に合わせる。
    /// 絵が変わると幅も変わるので、絵を決めてから呼ぶ。
    /// </summary>
    void ApplyWheelCycleHintLayout()
    {
        if (wheelCycleHintImage == null)
            return;

        Sprite sprite = ResolveWheelCycleHintDisplaySprite();
        RectTransform hintRect = wheelCycleHintImage.rectTransform;
        hintRect.anchorMin = hintRect.anchorMax = new Vector2(0f, 0.5f);
        hintRect.pivot = new Vector2(1f, 0.5f);
        hintRect.anchoredPosition = new Vector2(-wheelCycleHintGap, 0f);
        float hintAspect = sprite != null && sprite.rect.height > 0f
            ? Mathf.Clamp(sprite.rect.width / sprite.rect.height, 0.25f, 4f)
            : 1f;
        hintRect.sizeDelta = new Vector2(wheelCycleHintSize * Mathf.Min(1f, hintAspect), wheelCycleHintSize);
        hintRect.localScale = Vector3.one;

        wheelCycleHintImage.raycastTarget = false;
        wheelCycleHintImage.preserveAspect = true;
        // 白いキー絵を真鍮へ寄せる（キー表記は全画面で真鍮キャップ）。
        wheelCycleHintImage.color = UiTheme.BrassLight;
    }

    /// <summary>
    /// 入力機器に合わせて絵だけ差し替える。ここは実行中に変わってよい場所
    /// ―― キーボードとパッドを持ち替えたら表記も変わるべきだから。
    /// 変化が無ければ何も書かない（毎フレーム呼ばれる）。
    /// </summary>
    void ApplyWheelCycleHintSprite()
    {
        if (wheelCycleHintImage == null)
            return;

        Sprite sprite = ResolveWheelCycleHintDisplaySprite();
        if (wheelCycleHintImage.sprite != sprite)
        {
            wheelCycleHintImage.sprite = sprite;
            ApplyWheelCycleHintLayout();
        }

        if (wheelCycleHintImage.enabled != (sprite != null))
            wheelCycleHintImage.enabled = sprite != null;
    }

#if UNITY_EDITOR
    /// <summary>
    /// 実行前に一度だけ整えて、その結果を Prefab に残すための整形。
    /// 実行時には走らせない ―― 実行時に整えると Inspector でいじった値が起動と同時に消えて、
    /// 「エディタで見た絵」と「実際に出る絵」が食い違うから。
    /// </summary>
    [ContextMenu("実行前に整える（レイアウトを焼く）")]
    void BakeLayout()
    {
        CacheSlotArray();
        ResolveWheelCycleHintSprite();
        Undo.RegisterFullObjectHierarchyUndo(gameObject, "Bake skill hotbar layout");

        Vector2 size = new(slotSize, slotSize);
        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null)
                continue;

            RectTransform root = slot.root;
            root.anchorMin = root.anchorMax = new Vector2(1f, 0f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = size;

            if (slot.frameImage != null)
                EnsureStretchFill(slot.frameImage.rectTransform);

            if (slot.iconImage != null)
                EnsureIconFill(slot.iconImage.rectTransform);

            // 文字の刻印は使わない（発動ボタンはグリフで描く）。Prefab の KeyLabel は残したまま空にする。
            if (slot.keyLabel != null)
                slot.keyLabel.text = string.Empty;

            ResolveSlotPartsFromChildren(slot);

            if (slot.partLabel == null)
                slot.partLabel = CreatePartLabel(slot.root, runtimeFallback: false);
            else
                ApplyPartLabelLayout(slot.partLabel);

            if (slot.cooldownOverlay == null)
                slot.cooldownOverlay = CreateCooldownOverlay(slot, runtimeFallback: false);
            else
                ApplyCooldownOverlayLayout(slot.cooldownOverlay, slot.frameImage != null ? slot.frameImage.sprite : null);

            ResetCooldownOverlayState(slot.cooldownOverlay);

            // 重なり順 Frame → Icon → KeyLabel → PartLabel → CooldownOverlay →（WheelCycleHint）→（CastGlyph）。
            // 覆いは数字より手前、ボタン表記は覆いより手前。
            slot.partLabel.transform.SetAsLastSibling();
            slot.cooldownOverlay.transform.SetAsLastSibling();
        }

        if (wheelSlotLeft?.root != null)
        {
            if (wheelCycleHintImage == null)
            {
                Transform found = wheelSlotLeft.root.Find(WheelCycleHintName);
                wheelCycleHintImage = found != null
                    ? found.GetComponent<Image>()
                    : CreateWheelCycleHint(runtimeFallback: false);
            }

            if (wheelCycleHintImage.transform.parent != wheelSlotLeft.root)
                wheelCycleHintImage.transform.SetParent(wheelSlotLeft.root, false);

            ApplyWheelCycleHintSprite();
            ApplyWheelCycleHintLayout();
            wheelCycleHintImage.transform.SetAsLastSibling();
        }

        // 落ち着いた状態＝実行開始時の見た目。エディタでも同じ大きさにして、見たままにする。
        if (wheelRoot != null)
        {
            wheelRoot.localScale = Vector3.one * postRotationWheelScale;
            wheelRoot.localRotation = Quaternion.identity;
            EditorUtility.SetDirty(wheelRoot.gameObject);
        }

        EditorUtility.SetDirty(this);
        Debug.Log("[PlayerSkillHotbarHud] レイアウトを整えました。Prefab を保存してください。", this);
    }
#endif

    static void MarkRuntimeUiObject(GameObject go)
    {
        if (go == null)
            return;

        go.hideFlags = HideFlags.DontSave;
    }

    static void DestroyRuntimeUiObject(GameObject go)
    {
        if (go == null)
            return;

        if (Application.isPlaying)
            Destroy(go);
        else
            DestroyImmediate(go);
    }

    Sprite ResolveWheelCycleHintDisplaySprite()
    {
        if (GameSettings.CurrentInteractionInputDevice == GameSettings.InteractionInputDevice.Gamepad && gamepadWheelCycleHintSprite != null)
            return gamepadWheelCycleHintSprite;

        if (wheelCycleHintSprite != null)
            return wheelCycleHintSprite;

        if (wheelCycleHintImage != null && wheelCycleHintImage.sprite != null)
            return wheelCycleHintImage.sprite;

        return null;
    }

    void ResolveWheelCycleHintSprite()
    {
        if (wheelCycleHintSprite != null)
            return;

        if (wheelCycleHintImage != null && wheelCycleHintImage.sprite != null)
        {
            wheelCycleHintSprite = wheelCycleHintImage.sprite;
            return;
        }

#if UNITY_EDITOR
        wheelCycleHintSprite = LoadEditorArrowSprite(
            "Assets/_Project/RogueAI/UI/Art/Key Mouse/矢印キー_上下.png",
            null);
        if (wheelCycleHintSprite != null)
            return;

        wheelCycleHintSprite = LoadEditorArrowSprite(
            "Assets/_Project/RogueAI/UI/Sprites/SkillHotbar/SkillHotbar_RightArrowKey.png",
            null);
#endif
    }

#if UNITY_EDITOR
    static Sprite LoadEditorArrowSprite(string assetPath, string preferredName)
    {
        if (string.IsNullOrEmpty(assetPath))
            return null;

        Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
        Sprite fallback = null;
        for (int i = 0; i < assets.Length; i++)
        {
            if (assets[i] is not Sprite sprite)
                continue;

            fallback ??= sprite;
            if (!string.IsNullOrEmpty(preferredName) && sprite.name == preferredName)
                return sprite;
        }

        return fallback;
    }
#endif

    void UpdateWheelCycleHintVisibility()
    {
        ApplyWheelCycleHintSprite();
        if (wheelCycleHintImage == null)
            return;

        bool keyboardGlyph = Application.isPlaying && !ActionGlyph.IsPad;
        UpdateCycleGlyph(ShouldShowHud() && keyboardGlyph);

        bool show = ShouldShowHud() && !keyboardGlyph && ResolveWheelCycleHintDisplaySprite() != null;
        if (wheelCycleHintImage.gameObject.activeSelf != show)
            wheelCycleHintImage.gameObject.SetActive(show);

        if (show)
            wheelCycleHintImage.enabled = true;
    }

    void UpdateCooldownOverlays()
    {
        if (registry == null || wheelSlots == null)
            return;

        int effectiveCount = registry.GetWheelSkillCount();
        int effectiveSelected = registry.SelectedWheelIndex;

        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null || !slot.root.gameObject.activeSelf)
                continue;


            PlayerSkillDefinition skill = ResolveSkillForSlot(i, effectiveCount, effectiveSelected);
            Image overlay = slot.cooldownOverlay;
            if (overlay == null)
                continue;

            if (skill != null && registry.TryGetCooldownFill(skill, out float fill))
            {
                overlay.enabled = true;
                overlay.fillAmount = fill;
            }
            else
            {
                overlay.enabled = false;
                overlay.fillAmount = 0f;
            }
        }
    }

    PlayerSkillDefinition ResolveSkillForSlot(
        int slotIndex,
        int effectiveCount,
        int effectiveSelected)
    {
        if (effectiveCount <= 0 || registry == null)
            return null;

        bool selected = slotIndex == (int)WheelSlotKind.Left;
        int skillOffset = slotIndex;
        if (!selected && skillOffset >= effectiveCount)
            return null;

        int skillIndex = selected
            ? effectiveSelected
            : (effectiveSelected + skillOffset) % effectiveCount;

        return registry.GetWheelSkillAt(skillIndex);
    }

    void RefreshAll(bool immediate)
    {
        if (!ValidateLayout(logWarning: false))
        {
            LogWheel($"RefreshAll 中断: レイアウト未設定 immediate={immediate}");
            return;
        }

        VerifySlotParts(force: false);

        if (registry == null)
        {
            LogWheel($"RefreshAll: registry 未接続 → 空ホイール表示 immediate={immediate}");
            ApplyEmptyWheel(showAllSlots: true);
            if (rotateRoutine == null)
                ApplyWheelSettledLayout();
            return;
        }

        int count = registry.GetWheelSkillCount();
        int selected = registry.SelectedWheelIndex;
        int visualStep = registry.WheelVisualStep;

        if (!immediate
            && lastVisualStep >= 0
            && visualStep != lastVisualStep
            && rotateRoutine != null)
        {
            LogWheel($"回転中に visualStep 変化 → 現アニメを即完了 visualStep {lastVisualStep} → {visualStep}");
            CompleteWheelRotationInstantly(prepareForNextSpin: true);
        }

        if (!immediate
            && lastVisualStep >= 0
            && visualStep != lastVisualStep
            && rotateRoutine == null)
        {
            LogWheel($"回転開始 visualStep {lastVisualStep} -> {visualStep} skillCount={count} selected={selected}");
            
            float degrees = ResolveWheelRotationDegrees(lastVisualStep, visualStep);

            lastVisualStep = visualStep;
            rotateRoutine = StartCoroutine(CoRotateWheel(degrees));
            return;
        }

        if (!immediate && visualStep == lastVisualStep)
        {
            LogWheel($"SkillsChanged だが visualStep 変化なし ({visualStep}) → 内容のみ更新");
            ApplyWheelContents(selected, count);
            return;
        }

        lastVisualStep = visualStep;
        ApplyWheelContents(selected, count);
        ApplyWheelRotationImmediate(0f);
        if (rotateRoutine == null)
            ApplyWheelSettledLayout();
        if (immediate)
            LogWheel($"RefreshAll 初期化 visualStep={visualStep} skillCount={count}");
    }

    static float ResolveWheelRotationDegrees(int fromStep, int toStep)
    {
        int forward = (toStep - fromStep + 4) & 3;
        int backward = (fromStep - toStep + 4) & 3;
        if (forward == 0 && backward == 0)
            return 0f;

        return forward <= backward ? 90f * forward : -90f * backward;
    }

    static float SmoothStep01(float t) => t * t * (3f - 2f * t);

    void ApplyWheelLayoutVisual(float scale, float driftX)
    {
        if (wheelRoot == null)
            return;

        displayedWheelLayoutScale = scale;
        displayedWheelDriftX = driftX;
        wheelRoot.localScale = Vector3.one * scale;
        wheelRoot.anchoredPosition = wheelRootRestAnchoredPosition + new Vector2(driftX, 0f);
        wheelLayoutInitialized = true;
        SyncHubToWheel();
    }

    /// <summary>
    /// 軸をホイールの中心へ合わせる。回転だけは写さない。
    /// WheelRoot は大きさ 0 の点で、子のスロットはその点を中心に並んでいる ――
    /// なので同じアンカーで同じ anchoredPosition に置けば、そこが円の中心になる。
    /// </summary>
    void SyncHubToWheel()
    {
        if (hubRoot == null || wheelRoot == null)
            return;

        hubRoot.anchorMin = wheelRoot.anchorMin;
        hubRoot.anchorMax = wheelRoot.anchorMax;
        hubRoot.pivot = new Vector2(0.5f, 0.5f);
        hubRoot.anchoredPosition = wheelRoot.anchoredPosition;
        hubRoot.localRotation = Quaternion.identity;

        float hubScale = hubFollowsWheelScale ? wheelRoot.localScale.x / Mathf.Max(0.01f, postRotationWheelScale) : 1f;
        hubRoot.localScale = new Vector3(hubScale, hubScale, 1f);
    }

    /// <summary>軸（ドレインホール枠）のスクリーン中心。奪取アイコンの経由点に使う。</summary>
    public bool TryGetHubScreenCenter(out Vector2 screenCenter)
    {
        screenCenter = default;
        if (hubRoot == null || !hubRoot.gameObject.activeInHierarchy)
            return false;

        Canvas canvas = hubRoot.GetComponentInParent<Canvas>();
        Camera uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        screenCenter = RectTransformUtility.WorldToScreenPoint(uiCam, hubRoot.position);
        return true;
    }

    void ApplyWheelSettledLayout() =>
        ApplyWheelLayoutVisual(postRotationWheelScale, postRotationDriftX);

    void ApplyWheelActiveLayout() =>
        ApplyWheelLayoutVisual(1f, 0f);

    void CompleteWheelRotationInstantly(bool prepareForNextSpin)
    {
        if (rotateRoutine != null)
        {
            StopCoroutine(rotateRoutine);
            rotateRoutine = null;
        }

        StopWheelRotationAudio();

        wheelRotationZ = 0f;
        ApplyWheelRotationImmediate(0f);

        if (registry != null)
        {
            ApplyWheelContents(registry.SelectedWheelIndex, registry.GetWheelSkillCount());
            lastVisualStep = registry.WheelVisualStep;
        }

        if (prepareForNextSpin)
            ApplyWheelActiveLayout();
        else
            ApplyWheelSettledLayout();

        LogWheel($"回転即完了 prepareForNextSpin={prepareForNextSpin} visualStep={lastVisualStep}");
    }

    IEnumerator CoRotateWheel(float degrees)
    {
        LogWheel($"CoRotateWheel 開始 degrees={degrees} duration={rotationDuration} wheelRoot={(wheelRoot != null ? wheelRoot.name : "null")}");

        PlayWheelRotationAudio();

        if (displayedWheelLayoutScale < 0.95f)
            yield return CoExpandWheelForSpin();
        else
            ApplyWheelActiveLayout();

        float start = wheelRotationZ;
        float end = start + degrees;
        float elapsed = 0f;

        while (elapsed < rotationDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = SmoothStep01(Mathf.Clamp01(elapsed / rotationDuration));
            wheelRotationZ = Mathf.Lerp(start, end, t);
            ApplyWheelRotationImmediate(wheelRotationZ);
            yield return null;
        }

        wheelRotationZ = 0f;
        ApplyWheelRotationImmediate(0f);
        if (registry != null)
            ApplyWheelContents(registry.SelectedWheelIndex, registry.GetWheelSkillCount());

        StopWheelRotationAudio();

        yield return CoSettleWheelAfterRotation();

        rotateRoutine = null;
        LogWheel($"CoRotateWheel 完了 visualStep={(registry != null ? registry.WheelVisualStep : -1)}");
    }

    void PlayWheelRotationAudio()
    {
        AudioSource source = ResolveWheelRotateAudioSource();
        if (source == null || source.clip == null)
            return;

        source.loop = false;
        if (source.isPlaying)
            source.Stop();

        source.Play();
    }

    void StopWheelRotationAudio()
    {
        if (wheelRoot == null)
            return;

        AudioSource[] sources = wheelRoot.GetComponentsInChildren<AudioSource>(true);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source != null && source.isPlaying)
                source.Stop();
        }

        if (wheelRotateAudioSource != null && wheelRotateAudioSource.isPlaying)
            wheelRotateAudioSource.Stop();
    }

    AudioSource ResolveWheelRotateAudioSource()
    {
        if (wheelRotateAudioSource != null)
            return wheelRotateAudioSource;

        if (wheelRoot == null)
            return null;

        wheelRotateAudioSource = wheelRoot.GetComponentOrNull<AudioSource>()
            ?? wheelRoot.GetComponentInChildren<AudioSource>(true);
        return wheelRotateAudioSource;
    }

    void CacheWheelRootRestPose()
    {
        if (wheelRoot == null || wheelRootRestCached)
            return;

        wheelRootRestAnchoredPosition = wheelRoot.anchoredPosition;
        wheelRootRestCached = true;
    }

    IEnumerator CoExpandWheelForSpin()
    {
        if (wheelRoot == null)
            yield break;

        float startScale = wheelLayoutInitialized ? displayedWheelLayoutScale : postRotationWheelScale;
        float startDrift = wheelLayoutInitialized ? displayedWheelDriftX : postRotationDriftX;
        float duration = Mathf.Min(0.22f, rotationDuration * 0.4f);
        if (duration <= 0f)
        {
            ApplyWheelActiveLayout();
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = SmoothStep01(Mathf.Clamp01(elapsed / duration));
            ApplyWheelLayoutVisual(
                Mathf.Lerp(startScale, 1f, t),
                Mathf.Lerp(startDrift, 0f, t));
            yield return null;
        }

        ApplyWheelActiveLayout();
    }

    IEnumerator CoSettleWheelAfterRotation()
    {
        if (wheelRoot == null)
            yield break;

        float startScale = wheelRoot.localScale.x;
        float endScale = postRotationWheelScale;
        Vector2 startPos = wheelRoot.anchoredPosition;
        float elapsed = 0f;

        while (elapsed < postRotationSettleDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = SmoothStep01(Mathf.Clamp01(elapsed / postRotationSettleDuration));

            ApplyWheelLayoutVisual(
                Mathf.Lerp(startScale, endScale, t),
                Mathf.Lerp(startPos.x - wheelRootRestAnchoredPosition.x, postRotationDriftX, t));
            yield return null;
        }

        ApplyWheelSettledLayout();
    }

    void ApplyWheelContents(int selectedIndex, int count)
    {
        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null)
                continue;

            bool selected = i == (int)WheelSlotKind.Left;
            int skillOffset = i;

            PlayerSkillDefinition skill = null;
            int skillIndex = 0;
            if (count > 0 && (selected || skillOffset < count))
            {
                skillIndex = selected
                    ? selectedIndex
                    : (selectedIndex + skillOffset) % count;
                skill = registry.GetWheelSkillAt(skillIndex);
            }

            // 空いている脇の枠（上・右・下）は出さない（2026-11-16）。薄い空き枠が画面の右端・下端からはみ出して、消し忘れの枠に見えていた
            bool visible = selected || skill != null || !HideEmptySideSlots;
            ApplySlotVisual(slot, skill, selected, visible: visible, skillIndex: skillIndex);
        }
    }

    /// <summary>ON: 技の入っていない脇の枠を隠す（2026-11-16）。OFF で前のように空き枠を出す。</summary>
    public static bool HideEmptySideSlots = true;

    void ApplySlotVisual(
        WheelSlotView slot,
        PlayerSkillDefinition skill,
        bool selected,
        bool visible,
        int skillIndex = 0)
    {
        slot.root.gameObject.SetActive(visible);
        if (!visible)
            return;

        float alpha = selected ? 1f : inactiveSlotAlpha;
        float scale = selected ? selectedSlotScale : 1f;

        if (slot.canvasGroup != null)
            slot.canvasGroup.alpha = alpha;

        slot.root.localScale = Vector3.one * scale;

        if (slot.frameImage != null)
        {
            Sprite frameSprite = selected ? UiTheme.SlotSelected : UiTheme.Slot;
            if (frameSprite != null && slot.frameImage.sprite != frameSprite)
            {
                slot.frameImage.sprite = frameSprite;
                slot.frameImage.type = Image.Type.Sliced;
            }
            slot.frameImage.color = selected ? selectedFrameColor : frameColor;
        }

        bool hasSkill = skill != null;
        Sprite sprite = hasSkill ? skill.icon : ResolveEmptySlotSprite();

        // 魔力制（2026-10-16）: 今の魔力で 1 回ぶんも撃てない技は暗くする
        bool castable = hasSkill && registry != null
            && (registry.IsSlotInfinite(skillIndex) || registry.GetStockAt(skillIndex) > 0);

        if (slot.iconImage != null)
        {
            slot.iconImage.sprite = sprite;
            slot.iconImage.enabled = sprite != null;
            Color c = hasSkill ? assignedIconColor : emptyIconColor;
            if (hasSkill && !castable)
                c = new Color(c.r * 0.3f, c.g * 0.3f, c.b * 0.34f, c.a);
            slot.iconImage.color = c;
            slot.iconImage.preserveAspect = true;
            SkillElementBadge.Apply(slot.iconImage, hasSkill ? skill : null);
        }

        if (slot.keyLabel != null && slot.keyLabel.text.Length > 0)
            slot.keyLabel.text = string.Empty;

        // 魔力制（2026-10-16）: 残りの数は出さない（魔力はドレインホールのリングで見る）
        if (slot.partLabel != null)
            slot.partLabel.text = hasSkill && registry != null && registry.IsSlotInfinite(skillIndex) ? "∞" : "";

        // 魔力制（2026-10-16）: 右下に 1 回ぶんの魔力（案A）。アイコンを暗くしても札は明るいまま。
        bool showCost = hasSkill && registry != null && !registry.IsSlotInfinite(skillIndex) && skill.ManaUnit > 0;
        ApplyManaCostPlate(slot, showCost ? skill.ManaUnit : 0);
    }

    // ------------------------------------------------ 魔力コストの札（案A・実行時に作る）

    const string ManaCostPlateName = "ManaCostPlate";
    static Sprite s_costPlateSprite;
    static Sprite s_costDiamondSprite;

    void ApplyManaCostPlate(WheelSlotView slot, int cost)
    {
        if (slot?.root == null)
            return;

        Transform plateTf = slot.root.Find(ManaCostPlateName);
        if (cost <= 0)
        {
            if (plateTf != null && plateTf.gameObject.activeSelf)
                plateTf.gameObject.SetActive(false);
            return;
        }

        if (plateTf == null)
            plateTf = CreateManaCostPlate(slot.root);

        if (!plateTf.gameObject.activeSelf)
            plateTf.gameObject.SetActive(true);

        // 中央のドレインホールのリングに重ならないよう、軸に近い枠だけ内側へ寄せる
        Vector2 pos;
        switch (slot.kind)
        {
            case WheelSlotKind.Left: pos = new Vector2(-30f, 6f); break;
            case WheelSlotKind.Top: pos = new Vector2(-6f, 30f); break;
            default: pos = new Vector2(10f, -8f); break;
        }
        RectTransform prt = (RectTransform)plateTf;
        if (prt.anchoredPosition != pos)
            prt.anchoredPosition = pos;

        // 覆い（クールダウン）より手前に置く
        if (plateTf.GetSiblingIndex() != slot.root.childCount - 1
            && slot.cooldownOverlay != null
            && plateTf.GetSiblingIndex() < slot.cooldownOverlay.transform.GetSiblingIndex())
            plateTf.SetSiblingIndex(slot.cooldownOverlay.transform.GetSiblingIndex() + 1);

        Transform labelTf = plateTf.Find("Value");
        TextMeshProUGUI label = labelTf != null ? labelTf.GetComponent<TextMeshProUGUI>() : null;
        if (label != null)
        {
            string s = cost.ToString();
            if (label.text != s)
                label.text = s;
        }
    }

    Transform CreateManaCostPlate(RectTransform parent)
    {
        var go = new GameObject(ManaCostPlateName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        MarkRuntimeUiObject(go);

        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.sizeDelta = new Vector2(84f, 44f);
        rt.anchoredPosition = new Vector2(10f, -8f);

        Image bg = go.GetComponent<Image>();
        bg.sprite = CostPlateSprite();
        bg.type = Image.Type.Sliced;
        bg.color = Color.white;
        bg.raycastTarget = false;

        var dGo = new GameObject("Diamond", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        dGo.transform.SetParent(go.transform, false);
        MarkRuntimeUiObject(dGo);
        RectTransform drt = (RectTransform)dGo.transform;
        drt.anchorMin = drt.anchorMax = new Vector2(0f, 0.5f);
        drt.pivot = new Vector2(0.5f, 0.5f);
        drt.sizeDelta = new Vector2(24f, 30f);
        drt.anchoredPosition = new Vector2(20f, 0f);
        Image d = dGo.GetComponent<Image>();
        d.sprite = CostDiamondSprite();
        d.color = Color.white;
        d.raycastTarget = false;

        var tGo = new GameObject("Value", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        tGo.transform.SetParent(go.transform, false);
        MarkRuntimeUiObject(tGo);
        RectTransform trt = (RectTransform)tGo.transform;
        trt.anchorMin = new Vector2(0f, 0f);
        trt.anchorMax = new Vector2(1f, 1f);
        trt.offsetMin = new Vector2(34f, 1f);
        trt.offsetMax = new Vector2(-7f, -1f);
        TextMeshProUGUI t = tGo.GetComponent<TextMeshProUGUI>();
        UiTheme.StyleNumeric(t, UiTheme.TextStrong);
        t.alignment = TextAlignmentOptions.Center;
        t.enableAutoSizing = true;
        t.fontSizeMin = 14;
        t.fontSizeMax = 30;
        t.fontStyle = FontStyles.Bold;
        t.color = new Color(0.88f, 0.95f, 1f, 1f);
        t.raycastTarget = false;
        return go.transform;
    }

    static Sprite CostPlateSprite()
    {
        if (s_costPlateSprite != null)
            return s_costPlateSprite;

        const int W = 64, H = 64;
        const float R = 18f, rim = 3.2f;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        tex.hideFlags = HideFlags.DontSave;
        Color fill = new Color(0.06f, 0.05f, 0.08f, 0.94f);
        Color brass = new Color(0.86f, 0.70f, 0.40f, 1f);
        Color brassDark = new Color(0.45f, 0.33f, 0.17f, 1f);
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float fx = x + 0.5f, fy = y + 0.5f;
            float cx = Mathf.Clamp(fx, R, W - R), cy = Mathf.Clamp(fy, R, H - R);
            float dist = R - Mathf.Sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy)); // 縁からの内側距離
            float a = Mathf.Clamp01(dist + 0.5f);
            Color c;
            if (dist < rim)
            {
                float k = fy / H;
                c = Color.Lerp(brassDark, brass, k);
            }
            else
            {
                float k = Mathf.Clamp01(fy / H);
                c = Color.Lerp(fill, new Color(0.12f, 0.11f, 0.16f, 0.94f), k * 0.6f);
                c = Color.Lerp(brass, c, Mathf.Clamp01(dist - rim + 0.5f));
            }
            c.a *= a;
            px[y * W + x] = c;
        }
        tex.SetPixels(px);
        tex.Apply();
        s_costPlateSprite = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(R + 1, R + 1, R + 1, R + 1));
        s_costPlateSprite.hideFlags = HideFlags.DontSave;
        return s_costPlateSprite;
    }

    static Sprite CostDiamondSprite()
    {
        if (s_costDiamondSprite != null)
            return s_costDiamondSprite;

        const int W = 48, H = 60;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        tex.hideFlags = HideFlags.DontSave;
        Color dark = new Color(0.10f, 0.32f, 0.85f, 1f);
        Color light = new Color(0.55f, 0.85f, 1f, 1f);
        Color edge = new Color(0.85f, 0.97f, 1f, 1f);
        var px = new Color[W * H];
        float hx = W * 0.5f - 2f, hy = H * 0.5f - 2f;
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float u = Mathf.Abs(x + 0.5f - W * 0.5f) / hx;
            float v = Mathf.Abs(y + 0.5f - H * 0.5f) / hy;
            float m = u + v; // 1 で縁
            float pxDist = (1f - m) * Mathf.Min(hx, hy) * 0.8f;
            float a = Mathf.Clamp01(pxDist + 0.5f);
            // 左上が明るい面、右下が暗い面
            bool upperLeft = (x + 0.5f) < W * 0.5f == (y + 0.5f) > H * 0.5f;
            Color c = Color.Lerp(dark, light, ((y + 0.5f) / H) * 0.7f + (upperLeft ? 0.3f : 0f));
            c = Color.Lerp(edge, c, Mathf.Clamp01(pxDist - 1.2f));
            c.a = a;
            px[y * W + x] = c;
        }
        tex.SetPixels(px);
        tex.Apply();
        s_costDiamondSprite = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
        s_costDiamondSprite.hideFlags = HideFlags.DontSave;
        return s_costDiamondSprite;
    }

    Sprite ResolveEmptySlotSprite() =>
        emptySlotSprite != null ? emptySlotSprite : UiRingSprite.Vortex();

    void ApplyEmptyWheel(bool showAllSlots = false)
    {
        if (wheelSlots == null)
            return;

        for (int i = 0; i < wheelSlots.Length; i++)
        {
            WheelSlotView slot = wheelSlots[i];
            if (slot?.root == null)
                continue;

            bool selected = i == (int)WheelSlotKind.Left;
            bool visible = showAllSlots || selected;
            ApplySlotVisual(slot, null, selected, visible);
        }
    }

    void ApplyWheelRotationImmediate(float zDegrees)
    {
        if (wheelRoot == null)
        {
            LogWheel($"ApplyWheelRotation 失敗: wheelRoot が null (z={zDegrees})");
            return;
        }

        wheelRoot.localRotation = Quaternion.Euler(0f, 0f, zDegrees);
    }

    void UpdateVisibility()
    {
        if (rootCanvasGroup == null)
            return;

        float target = ShouldShowHud() ? 1f : hiddenMoveModeAlpha;
        displayedRootAlpha = Mathf.MoveTowards(displayedRootAlpha, target, fadeSpeed * Time.unscaledDeltaTime);
        rootCanvasGroup.alpha = displayedRootAlpha;
        rootCanvasGroup.blocksRaycasts = displayedRootAlpha > 0.05f;
        rootCanvasGroup.interactable = false;
    }

    bool ShouldShowHud()
    {
        if (!UiCursorPolicy.IsMoveMode)
            return false;

        if (PlayerInputModeState.IsCinematicBlockActive)
            return false;

        if (ItemBoxUI.IsInventoryOpen)
            return false;

        return true;
    }

    /// <summary>シーン内のホットバー（奪取演出の着地点解決用）。</summary>
    public static PlayerSkillHotbarHud FindActiveInstance()
    {
        return Object.FindFirstObjectByType<PlayerSkillHotbarHud>(FindObjectsInactive.Exclude);
    }

    /// <summary>
    /// レジストリ枠 index（0〜3）が今のホイール表示で乗っているスロットのスクリーン中心。
    /// </summary>
    /// <summary>レジストリ枠 index のアイコン画像（2026-10-20・初めて覚える演出で、着くまで隠すため）。</summary>
    public bool TryGetSkillSlotIcon(int skillSlotIndex, out Image icon)
    {
        icon = null;
        if (skillSlotIndex < 0 || skillSlotIndex >= 4)
            return false;
        if (wheelSlots == null)
            CacheSlotArray();
        if (!ValidateLayout(logWarning: false))
            return false;
        int selected = registry != null ? registry.SelectedWheelIndex : 0;
        int visualOffset = (skillSlotIndex - selected + 4) % 4;
        if (visualOffset < 0 || visualOffset >= wheelSlots.Length)
            return false;
        icon = wheelSlots[visualOffset]?.iconImage;
        return icon != null;
    }

    public bool TryGetSkillSlotScreenCenter(int skillSlotIndex, out Vector2 screenCenter)
    {
        screenCenter = default;
        if (skillSlotIndex < 0 || skillSlotIndex >= 4)
            return false;

        if (wheelSlots == null)
            CacheSlotArray();

        if (!ValidateLayout(logWarning: false))
            return false;

        int selected = registry != null ? registry.SelectedWheelIndex : 0;
        int visualOffset = (skillSlotIndex - selected + 4) % 4;
        if (visualOffset < 0 || visualOffset >= wheelSlots.Length)
            return false;

        WheelSlotView view = wheelSlots[visualOffset];
        RectTransform target = view?.iconImage != null
            ? view.iconImage.rectTransform
            : view?.root;
        if (target == null)
            return false;

        Vector3[] corners = new Vector3[4];
        target.GetWorldCorners(corners);
        Vector3 worldCenter = (corners[0] + corners[2]) * 0.5f;

        Camera uiCam = null;
        Canvas canvas = target.GetComponentInParent<Canvas>();
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            uiCam = canvas.worldCamera;

        screenCenter = RectTransformUtility.WorldToScreenPoint(uiCam, worldCenter);
        return true;
    }
}
