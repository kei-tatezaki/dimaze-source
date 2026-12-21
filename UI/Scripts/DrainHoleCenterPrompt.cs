using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 飲める攻撃が来ている間だけ、<b>画面中央（カーソルの横）</b>に「渦＋R 吸える！」を出す。
///
/// <b>なぜ中央なのか。</b>
/// 戦闘中の目は、敵とカーソルのある画面中央から動かない。
/// 手元の枠（<see cref="PlayerDimDecoyCooldownHud"/>）の脈は周辺視野に頼る合図で、
/// 気づいた人にしか効かない ―― 遊んだ人の多くは最後まで R を押さなかった。
/// 押すべき瞬間の合図は、押すべき瞬間に目がある場所へ置く。
///
/// <b>出す条件は「今押せば出る」ときだけ。</b>
/// クールダウン中・溜め中・渦が出ている間は出さない。押しても出ない時に
/// 「押せ」と言うと、合図そのものが信用されなくなる。
///
/// 旗は手元の枠と同じ <see cref="AbsorbableThreatSignal"/>、色も同じ
/// （吸引シャードの色）。敵の印・手元の枠・中央の合図が同じ色で同時に光るので、
/// 3つが同じ話だと説明なしで繋がる。
///
/// 見た目の部品は Awake で自前に組む（Prefab には本体だけ置けばよい）。
/// 位置・大きさ・色・速さは Inspector で直接いじる。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class DrainHoleCenterPrompt : MonoBehaviour
{
    [Header("配置（画面中央＝カーソルからの距離。Canvas 単位）")]
    [Tooltip("カーソルを囲む輪の直径。")]
    [SerializeField, Min(16f)] float ringDiameter = 130f;

    [Tooltip("「渦＋R 吸える！」の行を、中央からどれだけ右へずらすか。")]
    [SerializeField] Vector2 rowOffset = new(92f, 0f);

    [SerializeField, Min(8f)] float iconSize = 68f;
    [SerializeField, Min(8f)] float keycapHeight = 64f;
    [SerializeField, Min(8f)] float labelFontSize = 52f;
    [SerializeField, Min(0f)] float gap = 12f;

    [Header("大きさ")]
    [Tooltip("全体の倍率。上の寸法は 1920×1080 基準の px。")]
    [SerializeField, Range(0.5f, 2f)] float promptScale = 1.1f;

    [Tooltip("慣れるまでの倍率（promptScale に掛ける）。\n"
        + "初見の人には大きく、覚えた人には邪魔にならない大きさへ縮める。"
        + "敵の予兆のすぐ横に出るので、ずっと大きいままだと予兆そのものを隠す。")]
    [SerializeField, Range(1f, 2f)] float introScale = 1.35f;

    [Tooltip("合図が出ている間に R を押した回数がこれに達したら、通常の大きさへ縮める（プレイ中のみ数える）。")]
    [SerializeField, Min(0)] int introUntilUses = 3;

    [Tooltip("発動に使う InputAction。割り当てを変えたら表示もついてくる。")]
    [SerializeField] string castActionPath = "Player/Decoy";

    [Tooltip("行の下に敷く暗い帯。明るい床の上でも文字が沈まないようにする。")]
    [SerializeField] Color backdropColor = new(0.03f, 0.05f, 0.12f, 0.62f);
    [SerializeField, Min(0f)] float backdropPadding = 14f;

    [Header("色")]
    [Tooltip("<b>吸引シャード・手元の枠の脈と同じ色にすること。</b>色が揃っているから3つが繋がる。")]
    [SerializeField] Color signalColor = new(0.55f, 0.85f, 1f, 1f);

    [SerializeField] Color labelOutlineColor = new(0.04f, 0.06f, 0.14f, 1f);

    [Header("動き（実時間）")]
    [Tooltip("出るときの速さ。攻撃の予兆は短いので、ほぼ即座に出す。")]
    [SerializeField, Min(0.1f)] float fadeInSpeed = 14f;

    [Tooltip("消えるときの速さ。一瞬で消すと「点滅した」だけになって読めない。")]
    [SerializeField, Min(0.1f)] float fadeOutSpeed = 5f;

    [Tooltip("外へ広がる輪の、1秒あたりの回数。")]
    [SerializeField, Range(0.3f, 4f)] float ringPulsesPerSecond = 1.6f;

    [Tooltip("出るときに右から滑り込む距離。動きがあると周辺視野でも拾える。")]
    [SerializeField, Min(0f)] float slideInDistance = 26f;

    [Header("文字")]
    [Tooltip("空なら手元の枠と同じフォントを拾う（日本語グリフが要る）。")]
    [SerializeField] TMP_FontAsset font;

    [SerializeField] string labelKey = "hud.drain_hole.absorbable";

    [Tooltip("行の左に出すドレインホールのアイコン。空なら手元の枠の絵 → 同心円の順に拾う。"
        + "手元の枠は今は丸い皿の絵しか持っていないので、白い丸が出ていた（2026-10-27）。")]
    [SerializeField] Sprite drainHoleIcon;

    [Header("出すかどうか")]
    [Tooltip("OFF（既定）: 吸える攻撃が来ても中央の「吸える！」を出さない。吸えるかどうかは魔法陣の光だけで伝え、プレイヤーに見つけさせる（2026-10-14）。ON で以前の合図に戻る。")]
    [SerializeField] bool showWhenAbsorbable;

    [Tooltip("ON（既定）: 魔法を 1 つも覚えていない間だけは、showWhenAbsorbable が OFF でも合図を出す。"
        + "最初の 1 回（魔法の壁・ゴロツキの魔法陣）で「右クリックで吸える」を確実に伝える。1 つ覚えたら出さない（2026-10-27 本人）。")]
    [SerializeField] bool showUntilFirstSpellLearned = true;

    [Tooltip("ON: 照準の先に食いつける杭があるとき、画面の真ん中に「食いつく！」を出す。\n"
        + "2026-11-11 から杭の上にキーを出す（MagicStakeBitePrompt）ので既定 OFF。")]
    [SerializeField] bool showStakeBite = false;

    [Header("デバッグ")]
    [Tooltip("ON: 条件に関係なく出しっぱなしにする（配置の確認用）。")]
    [SerializeField] bool forceShow;

    const string RootName = "PromptRoot";

    CanvasGroup group;
    RectTransform promptRoot;
    RectTransform ringSteady;
    RectTransform ringPulse;
    Image ringPulseImage;
    Image ringSteadyImage;
    RectTransform row;
    Image backdrop;
    Image iconImage;
    RectTransform glyphHost;
    float glyphWidth;
    TMP_FontAsset resolvedFont;
    TextMeshProUGUI label;

    /// <summary>合図が出ている間に押した回数。ドメインリロードを切っていてもプレイごとに戻す。</summary>
    static int s_usesWhilePrompted;
    bool wasCharging;
    float displayedScale = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_usesWhilePrompted = 0;

    PlayerDrainHoleSkill skill;
    float rebindTimer;
    float weight;
    string appliedKeyText;
    bool appliedPad;
    string appliedLabelText;

    /// <summary>配置確認用。ツールやテストから出しっぱなしにする。</summary>
    public bool ForceShow
    {
        get => forceShow;
        set => forceShow = value;
    }

    void Awake()
    {
        EnsureBuilt();
        ApplyAlpha(0f);
    }

    void OnEnable()
    {
        weight = 0f;
        appliedKeyText = null;
        appliedLabelText = null;
    }

    void Update()
    {
        EnsureBuilt();

        CountUseWhilePrompted();

        bool wanted = forceShow || ShouldShow();
        float speed = wanted ? fadeInSpeed : fadeOutSpeed;
        weight = Mathf.MoveTowards(weight, wanted ? 1f : 0f, Time.unscaledDeltaTime * speed);

        if (weight <= 0.001f)
        {
            ApplyAlpha(0f);
            return;
        }

        RefreshTexts();
        RepairLabelAfterFontSwap();
        Animate();
    }

    // ── 条件 ──────────────────────────────────────

    /// <summary>今の合図が「杭に食いつく」かどうか（2026-11-09）。消えていく間は最後の種類を保つ。</summary>
    bool stakeMode;

    bool ShouldShow()
    {
        if (ShouldShowAbsorb())
        {
            stakeMode = false;
            return true;
        }
        if (showStakeBite && ShouldShowStakeBite())
        {
            stakeMode = true;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 照準の先に刺さった魔力の杭があり、今 R を押せば食いついて飛べるとき（2026-11-09）。
    /// 吸える攻撃の合図が優先。杭はクールダウンと無関係に食いつけるので、クールダウン中も出す。
    /// </summary>
    bool ShouldShowStakeBite()
    {
        if (!UiCursorPolicy.IsMoveMode
            || PlayerInputModeState.IsCinematicBlockActive
            || ItemBoxUI.IsInventoryOpen
            || MagicStakeGrapple.IsPulling)
        {
            return false;
        }

        PlayerDrainHoleSkill s = ResolveSkill();
        if (s == null || !s.isActiveAndEnabled || s.IsCharging || !s.IsUsable)
            return false;

        return MagicStakeGrapple.HasTarget(s.transform);
    }

    bool ShouldShowAbsorb()
    {
        if (!showWhenAbsorbable && !(showUntilFirstSpellLearned && HasNoSpellLearned()))
            return false;

        if (!AbsorbableThreatSignal.IsActive)
            return false;

        if (!UiCursorPolicy.IsMoveMode
            || PlayerInputModeState.IsCinematicBlockActive
            || ItemBoxUI.IsInventoryOpen)
        {
            return false;
        }

        PlayerDrainHoleSkill s = ResolveSkill();
        if (s == null || !s.isActiveAndEnabled || !s.IsUsable)
            return false;

        if (s.IsCharging || s.IsNetActive)
            return false;

        return s.CooldownRemainingSeconds <= 0.001f;
    }

    TMP_FontAsset labelFontApplied;

    /// <summary>
    /// 英語表示では LatinFontSwap が書体を英字用（Fira Sans）に替える。Fira のアトラスは文字の周りの余白が小さく、
    /// 太字＋太らせ 0.18＋縁取り 0.28 を重ねると、隣の文字の絵まで拾って「Drain it!」が崩れていた（2026-10-27）。
    /// 書体が替わったのに気づいたら、その書体のマテリアルを付け直し、日本語の書体以外では
    /// 太らせを外して縁取りを 0.2 に抑える（実画面で崩れないことを確認した値）。
    ///
    /// <b>マテリアルは自分で複製して持つ（2026-10-27 夜）。</b>前の版は fontSharedMaterial を付け直したあと
    /// outlineWidth を書いていたが、TMP はそのとき<b>前に作った日本語書体のマテリアルの複製</b>を使い回して
    /// 付け直してしまい、Fira の字を Noto の絵で描いて崩れたままだった（実測: font=FiraSans, mat=NotoSansJP の複製）。
    /// 今は書体のマテリアルを複製して縁取り・太らせを直接書き、TMP の outlineWidth / fontMaterial は通さない。
    /// 毎フレーム、マテリアルの絵（アトラス）が書体と合っているかも見て、ずれたら作り直す。
    /// </summary>
    void RepairLabelAfterFontSwap()
    {
        if (label == null || label.font == null)
            return;

        Material current = label.fontSharedMaterial;
        bool atlasMatches = current != null
            && current.HasProperty(ShaderUtilities.ID_MainTex)
            && current.GetTexture(ShaderUtilities.ID_MainTex) == label.font.atlasTexture;
        if (label.font == labelFontApplied && atlasMatches)
            return;

        labelFontApplied = label.font;
        bool original = label.font == resolvedFont;

        Material source = label.font.material;
        if (source == null)
            return;
        if (labelMaterialInstance != null)
            Destroy(labelMaterialInstance);
        labelMaterialInstance = new Material(source) { name = source.name + " (DrainPrompt)" };
        if (labelMaterialInstance.HasProperty(ShaderUtilities.ID_OutlineWidth))
            labelMaterialInstance.SetFloat(ShaderUtilities.ID_OutlineWidth, original ? 0.28f : 0.2f);
        if (labelMaterialInstance.HasProperty(ShaderUtilities.ID_OutlineColor))
            labelMaterialInstance.SetColor(ShaderUtilities.ID_OutlineColor, labelOutlineColor);
        if (labelMaterialInstance.HasProperty(ShaderUtilities.ID_FaceDilate))
            labelMaterialInstance.SetFloat(ShaderUtilities.ID_FaceDilate, original ? 0.18f : 0f);
        labelMaterialInstance.EnableKeyword(ShaderUtilities.Keyword_Outline);

        label.fontSharedMaterial = labelMaterialInstance;
        label.ForceMeshUpdate(true, true);
    }

    Material labelMaterialInstance;

    void OnDestroy()
    {
        if (labelMaterialInstance != null)
            Destroy(labelMaterialInstance);
    }

    PlayerSkillRegistry registry;
    float registryRebindTimer;

    /// <summary>魔法（奪った技）を 1 つも覚えていないか。プレイヤーが見つからないときは false（出さない）。</summary>
    bool HasNoSpellLearned()
    {
        if (registry == null)
        {
            registryRebindTimer -= Time.unscaledDeltaTime;
            if (registryRebindTimer > 0f)
                return false;
            registryRebindTimer = 0.5f;
            registry = FindFirstObjectByType<PlayerSkillRegistry>(FindObjectsInactive.Exclude);
            if (registry == null)
                return false;
        }

        var learned = registry.LearnedSkills;
        for (int i = 0; i < learned.Count; i++)
        {
            if (learned[i] != null)
                return false;
        }

        return true;
    }

    /// <summary>合図が見えている間に溜めへ入った ＝ 合図を見て押した。</summary>
    void CountUseWhilePrompted()
    {
        PlayerDrainHoleSkill s = skill;
        bool charging = s != null && s.IsCharging;
        if (charging && !wasCharging && weight > 0.5f)
            s_usesWhilePrompted++;
        wasCharging = charging;
    }

    PlayerDrainHoleSkill ResolveSkill()
    {
        if (skill != null)
            return skill;

        rebindTimer -= Time.unscaledDeltaTime;
        if (rebindTimer > 0f)
            return null;

        rebindTimer = 0.5f;
        skill = FindFirstObjectByType<PlayerDrainHoleSkill>(FindObjectsInactive.Exclude);
        return skill;
    }

    // ── 見た目 ──────────────────────────────────────

    void Animate()
    {
        float w = weight * weight * (3f - 2f * weight);
        ApplyAlpha(w);

        // 外へ広がって消える輪（ソナー）。中央に目があるので、動く物で「今」を刻む。
        float phase = Mathf.Repeat(Time.unscaledTime * ringPulsesPerSecond, 1f);
        if (ringPulse != null)
        {
            float s = Mathf.Lerp(0.9f, 1.55f, phase);
            ringPulse.localScale = new Vector3(s, s, 1f);
            Color c = signalColor;
            c.a = (1f - phase) * (1f - phase) * 0.85f;
            ringPulseImage.color = c;
        }

        if (ringSteady != null)
        {
            float breathe = 1f + 0.05f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f * ringPulsesPerSecond);
            ringSteady.localScale = new Vector3(breathe, breathe, 1f);
            ringSteadyImage.color = signalColor;
        }

        if (row != null)
            row.anchoredPosition = rowOffset + new Vector2((1f - w) * slideInDistance, 0f);

        // 慣れたら縮める。切り替わりはゆっくり（出ている最中に急に縮むと、何かが起きたように見える）。
        float targetScale = promptScale * (s_usesWhilePrompted < introUntilUses ? introScale : 1f);
        displayedScale = displayedScale < 0f
            ? targetScale
            : Mathf.MoveTowards(displayedScale, targetScale, Time.unscaledDeltaTime * 0.6f);
        if (promptRoot != null)
            promptRoot.localScale = new Vector3(displayedScale, displayedScale, 1f);
    }

    void ApplyAlpha(float alpha)
    {
        if (group == null)
            return;

        if (!Mathf.Approximately(group.alpha, alpha))
            group.alpha = alpha;
    }

    void RefreshTexts()
    {
        if (iconImage != null && iconImage.sprite == null)
        {
            PlayerDimDecoyCooldownHud hud = drainHoleIcon != null ? null : PlayerDimDecoyCooldownHud.FindActiveInstance();
            Sprite icon = drainHoleIcon != null ? drainHoleIcon : (hud != null ? hud.SlotIconSprite : null);
            iconImage.sprite = icon != null ? icon : UiRingSprite.Vortex();
            iconImage.color = icon != null ? Color.white : signalColor;
        }

        bool pad = ActionGlyph.IsPad;
        string keyText = ActionGlyph.ResolveGlyphKey(castActionPath, pad, pad ? "RT" : "R");
        string labelText = GameStrings.Get(stakeMode ? "hud.magic_stake.bite" : labelKey);

        if (keyText == appliedKeyText && pad == appliedPad && labelText == appliedLabelText)
            return;

        appliedKeyText = keyText;
        appliedPad = pad;
        appliedLabelText = labelText;

        if (glyphHost != null)
            glyphWidth = ActionGlyph.Rebuild(glyphHost, keyText, pad, keycapHeight, resolvedFont);

        if (label != null)
        {
            label.text = labelText;
            label.color = signalColor;
        }

        LayoutRow();
    }

    /// <summary>アイコン → キーキャップ → 文字 の順に横へ並べる。キャップ幅は R / R2 で変わる。</summary>
    void LayoutRow()
    {
        float x = 0f;

        if (iconImage != null)
        {
            RectTransform r = iconImage.rectTransform;
            r.anchoredPosition = new Vector2(x, 0f);
            x += iconSize + gap;
        }

        if (glyphHost != null)
        {
            float width = glyphWidth > 0f ? glyphWidth : keycapHeight;
            glyphHost.anchoredPosition = new Vector2(x + width * 0.5f, 0f);
            x += width + gap;
        }

        float right = x;
        if (label != null)
        {
            label.rectTransform.anchoredPosition = new Vector2(x, 0f);
            right = x + label.GetPreferredValues(label.text).x;
        }

        if (backdrop != null)
        {
            RectTransform r = backdrop.rectTransform;
            r.anchoredPosition = new Vector2(-backdropPadding, 0f);
            r.sizeDelta = new Vector2(right + backdropPadding * 2f, Mathf.Max(iconSize, keycapHeight) + backdropPadding * 1.2f);
        }
    }

    // ── 組み立て ──────────────────────────────────────

    void EnsureBuilt()
    {
        if (promptRoot != null)
            return;

        RectTransform self = (RectTransform)transform;

        Transform existing = transform.Find(RootName);
        if (existing != null)
            Destroy(existing.gameObject);

        promptRoot = NewRect(RootName, self);
        promptRoot.anchorMin = promptRoot.anchorMax = new Vector2(0.5f, 0.5f);
        promptRoot.pivot = new Vector2(0.5f, 0.5f);
        promptRoot.sizeDelta = Vector2.zero;
        promptRoot.anchoredPosition = Vector2.zero;

        group = promptRoot.gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        ringPulseImage = NewImage("RingPulse", promptRoot, UiRingSprite.Ring(), ringDiameter);
        ringPulse = ringPulseImage.rectTransform;

        ringSteadyImage = NewImage("RingSteady", promptRoot, UiRingSprite.Ring(), ringDiameter);
        ringSteady = ringSteadyImage.rectTransform;

        row = NewRect("Row", promptRoot);
        row.anchorMin = row.anchorMax = new Vector2(0.5f, 0.5f);
        row.pivot = new Vector2(0f, 0.5f);
        row.sizeDelta = new Vector2(0f, keycapHeight);
        row.anchoredPosition = rowOffset;

        backdrop = NewImage("Backdrop", row, UiKeycapBadge.GetRoundedSprite(), 10f);
        backdrop.type = Image.Type.Sliced;
        backdrop.color = backdropColor;
        RectTransform backRect = backdrop.rectTransform;
        backRect.anchorMin = backRect.anchorMax = new Vector2(0f, 0.5f);
        backRect.pivot = new Vector2(0f, 0.5f);

        iconImage = NewImage("Icon", row, null, iconSize);
        iconImage.preserveAspect = true;
        RectTransform iconRect = iconImage.rectTransform;
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);

        resolvedFont = ResolveFont();

        glyphHost = ActionGlyph.EnsureHost(row, "Glyph", new Vector2(0f, 0.5f), Vector2.zero);

        label = NewLabel("Label", row, resolvedFont);
        // 英語でも日本語の書体のまま出す（日本語の書体は英字も持っている）。
        // Fira Sans へ差し替えると、この文字だけ崩れて描かれる不具合が残っていた（2026-10-27 夜）。
        label.gameObject.AddComponent<LatinFontRole>().role = LatinFontRole.Role.Keep;
        RectTransform labelRect = label.rectTransform;
        labelRect.anchorMin = labelRect.anchorMax = new Vector2(0f, 0.5f);
        labelRect.pivot = new Vector2(0f, 0.5f);
        labelRect.sizeDelta = new Vector2(400f, keycapHeight * 1.4f);
        label.fontSize = labelFontSize;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.overflowMode = TextOverflowModes.Overflow;
        label.outlineWidth = 0.28f;
        label.outlineColor = labelOutlineColor;
        UiKeycapBadge.Thicken(label, 0.18f);
        label.color = signalColor;
    }

    TMP_FontAsset ResolveFont()
    {
        if (font != null)
            return font;

        // 日本語の入った太字。手元の枠（PlayerDimDecoyCooldownHud）は今は無いので、そこから拾うと
        // TMP の既定フォントになり「吸える！」が化けていた（2026-10-27）。
        TMP_FontAsset themed = UiTheme.FontBodyBold;
        if (themed != null)
            return themed;

        PlayerDimDecoyCooldownHud hud = PlayerDimDecoyCooldownHud.FindActiveInstance();
        if (hud != null)
        {
            TextMeshProUGUI any = hud.GetComponentInChildren<TextMeshProUGUI>(true);
            if (any != null && any.font != null)
                return any.font;
        }

        return TMP_Settings.defaultFontAsset;
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static Image NewImage(string name, Transform parent, Sprite sprite, float size)
    {
        RectTransform rect = NewRect(name, parent);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(size, size);

        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        return image;
    }

    static TextMeshProUGUI NewLabel(string name, Transform parent, TMP_FontAsset font)
    {
        RectTransform rect = NewRect(name, parent);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null)
            text.font = font;
        text.raycastTarget = false;
        text.text = string.Empty;
        return text;
    }
}
