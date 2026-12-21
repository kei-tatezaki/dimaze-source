using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 「目標」の表示。<see cref="QuestLog.GetCurrent"/> だけを見る。
///
/// ■ 2 か所に出す
/// ・中央の帯（画面中央の少し上）: 目標が追加された／達成したときに大きく 1 回だけ出す。
///   追加のときは、文字が縮みながら左の定位置へ飛んでいく。「次からはあそこを見ればいい」を覚えてもらう
/// ・左の定位置（取得フィードとバックパックの輪の間）: 小見出し「目標」＋ひし形＋文言
///
/// ■ 左の定位置をいつ見せるか
/// ・拠点: ずっと
/// ・ダンジョン: 追加・達成から数秒（戦闘中でも）／戦闘でない状態でしばらく動かなければ出す／動くか戦闘で引っ込む
/// ・ロード・演出・ガイド・メニューの間はどこでも隠す
///
/// Main Canvas プレハブの直下に置く（位置はエディタで動かせる）。子と中央の帯は実行時に作る。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class QuestTrackerHud : MonoBehaviour
{
    [Header("音")]
    [SerializeField] AudioClip addedClip;
    [SerializeField, Range(0f, 1f)] float addedVolume = 1f;
    [SerializeField] AudioClip completedClip;
    [SerializeField, Range(0f, 1f)] float completedVolume = 1f;

    [Header("中央の帯")]
    [Tooltip("目標の追加・達成を、画面中央に大きく出す。")]
    [SerializeField] bool showCenterBanner = true;
    [Tooltip("画面中央からの高さ（1080p 基準）。照準より少し上。")]
    [SerializeField] float bannerY = 190f;
    [Tooltip("中央に出しておく秒数（飛び始めるまで）。")]
    [SerializeField, Min(0.2f)] float bannerHoldSeconds = 1.1f;
    [Tooltip("左の定位置へ飛ぶ秒数。")]
    [SerializeField, Min(0.1f)] float bannerFlySeconds = 0.45f;

    [Header("いつ見せるか（ダンジョン）")]
    [Tooltip("追加・達成のあと出しておく秒数（実時間）。")]
    [SerializeField, Min(0.5f)] float announceSeconds = 5f;
    [Tooltip("戦闘していない状態で、この秒数動かずにいたら出す。")]
    [SerializeField, Min(0.5f)] float idleSecondsToShow = 6f;
    [Tooltip("この速さ（m/s）未満なら「動いていない」とみなす。")]
    [SerializeField, Min(0f)] float idleMoveThreshold = 0.4f;
    [Tooltip("プレイヤーに敵意を向けた敵がこの距離（m）以内にいたら戦闘中。")]
    [SerializeField, Min(1f)] float combatEnemyRadius = 22f;
    [Tooltip("プレイヤーが当てた／当てられたあと、この秒数は戦闘中とみなす。")]
    [SerializeField, Min(0f)] float combatGraceSeconds = 3f;

    [Header("動き")]
    [SerializeField, Min(0f)] float slideDistance = 40f;
    [SerializeField, Min(0.01f)] float fadeSeconds = 0.3f;
    [Tooltip("達成の線を引いてから次の目標に入れ替わるまで（実時間・秒）。")]
    [SerializeField, Min(0f)] float completeHoldSeconds = 1.3f;
    [Tooltip("追加のあと、ひし形を明滅させる秒数。")]
    [SerializeField, Min(0f)] float bulletPulseSeconds = 4f;

    // 左の定位置の寸法（1920x1080 基準）
    const float Width = 480f;
    const float Height = 92f;
    const float TextLeft = 52f;
    const float BulletX = 31f;
    // 文言の行。小見出しの下端（56）と帯の底（0）のちょうど真ん中（28）に文字の中心が来る
    const float RowY = 8f;
    const float MaxTextWidth = 420f;
    const float StepFontSize = 32f;

    // 中央の帯の寸法
    const float BannerWidth = 980f;
    const float BannerHeight = 132f;
    const float BannerFontSize = 48f;

    static readonly Color DoneColor = UiTheme.Stamina;
    static Sprite s_fadeBoth;

    // 左の定位置
    CanvasGroup group;
    RectTransform content;
    CanvasGroup textGroup;
    RectTransform textBlock;
    TextMeshProUGUI headerLabel;
    TextMeshProUGUI stepLabel;
    Image bullet;
    Image burst;
    Image strike;
    Image sweep;

    // 中央の帯
    RectTransform banner;
    CanvasGroup bannerGroup;
    CanvasGroup bannerFrameGroup;
    Image bannerBand;
    Image bannerLineTop;
    Image bannerLineBottom;
    TextMeshProUGUI bannerHeader;
    Image bannerGemLeft;
    Image bannerGemRight;
    TextMeshProUGUI bannerText;
    Image bannerStrike;

    QuestInstance shownQuest;
    int shownStep = -1;
    bool pendingComplete;
    bool busy;
    float visible;              // 0..1（左の定位置全体）
    float landingReveal = 1f;   // 中央の帯が出ている間は 0。文字が飛び始めたら 1 へ（空の定位置を見せない）
    float announceUntil = -1f;  // この時刻まではダンジョンでも出す
    float pulseUntil = -1f;
    float idleSeconds;
    float lastCombatHitTime = -999f;
    Transform player;
    Vector3 lastPlayerPos;
    bool hasLastPlayerPos;

    // ---------------------------------------------------------------- Unity

    void Awake()
    {
        Build();
        BuildBanner();
        group.alpha = 0f;
    }

    void OnEnable()
    {
        QuestLog.StepCompleted += HandleStepCompleted;
        GameSettings.LanguageChanged += HandleLanguageChanged;
        Health.AnyDamageApplied += HandleAnyDamage;
        busy = false;
        if (bannerGroup != null)
            bannerGroup.alpha = 0f;
        StartCoroutine(CoLoop());
    }

    void OnDisable()
    {
        landingReveal = 1f;
        QuestLog.StepCompleted -= HandleStepCompleted;
        GameSettings.LanguageChanged -= HandleLanguageChanged;
        Health.AnyDamageApplied -= HandleAnyDamage;
        busy = false;
        if (bannerGroup != null)
            bannerGroup.alpha = 0f;
    }

    void OnDestroy()
    {
        if (banner != null)
            Destroy(banner.gameObject);
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        UpdateIdle();

        float target = WantVisible() ? 1f : 0f;
        visible = Mathf.MoveTowards(visible, target, dt / fadeSeconds);
        float e = EaseOutCubic(visible);
        group.alpha = e * landingReveal;
        content.anchoredPosition = new Vector2(-(1f - e) * slideDistance, 0f);

        // 中央の帯も、ロードや演出の間は消す
        if (IsBlocked() && bannerGroup.alpha > 0f)
            bannerGroup.alpha = 0f;

        UpdatePulse();
        UpdateHeader();
        UpdateLiveText();
    }

    float nextLiveTextTime;

    /// <summary>目標の文に数（例: 檻の間の「0/1」）が入っているとき、進んだら書き換える（2026-11-13）。</summary>
    void UpdateLiveText()
    {
        if (busy || shownQuest == null || shownQuest.IsCompleted || Time.unscaledTime < nextLiveTextTime)
            return;
        nextLiveTextTime = Time.unscaledTime + 0.25f;
        var step = shownQuest.CurrentStep;
        if (step == null || step.TextArgs == null || step.TextArgs.Length == 0)
            return;
        string text = step.ResolveText();
        if (text != stepLabel.text)
            stepLabel.text = text;
    }

    // ---------------------------------------------------------------- 見出し＝メインの目標

    string shownHeader;

    /// <summary>
    /// 見出しには、ランの間ずっと続くメインの目標（例: 5 層へ向かえ）を出す。
    /// 下の大きな文字は層の中の目標（鍵を手に入れろ など）。目標が無い場面（拠点）は従来どおり「目標」。
    /// </summary>
    void UpdateHeader()
    {
        string goal = RunGoal.ResolveText();
        string text = string.IsNullOrEmpty(goal) ? GameStrings.Get("quest.header") : goal;
        if (text == shownHeader)
            return;
        shownHeader = text;
        headerLabel.text = text;
        headerLabel.characterSpacing = string.IsNullOrEmpty(goal) ? 8f : 2f;
        headerLabel.fontSize = string.IsNullOrEmpty(goal) ? 18f : 21f;
    }

    void UpdatePulse()
    {
        if (busy || Time.unscaledTime >= pulseUntil || shownQuest == null)
            return;
        float remain = pulseUntil - Time.unscaledTime;
        float fade = Mathf.Clamp01(remain / 0.6f); // 終わり際は静かに戻す
        float w = (Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f * 1.1f) * 0.5f + 0.5f) * fade;
        bullet.color = Color.Lerp(UiTheme.Brass, UiTheme.BrassLight, w);
        bullet.rectTransform.localScale = Vector3.one * (1f + 0.18f * w);
        if (remain <= Time.unscaledDeltaTime)
        {
            bullet.color = UiTheme.Brass;
            bullet.rectTransform.localScale = Vector3.one;
        }
    }

    // ---------------------------------------------------------------- いつ見せるか

    bool WantVisible()
    {
        if (shownQuest == null && !busy)
            return false;
        if (IsBlocked())
            return false;
        if (MainObjectives.IsInHub)
            return true;
        if (Time.unscaledTime < announceUntil)
            return true;
        if (IsInCombat())
            return false;
        return idleSeconds >= idleSecondsToShow;
    }

    static bool IsBlocked() =>
        (UiPanelBlockState.IsBlocked && !(KeyRevealShot.IsPlaying && !UiPanelBlockState.IsLoading)) // 鍵へのカメラ中は目標を出したまま（10/16）
        || !UiPanelStack.IsEmpty
        || GameplayGuideDirector.ShouldSuppressObjectiveUi()
        || FloorTitleCard.IsShowing; // 層の名前が先、目標はその後

    bool IsInCombat()
    {
        if (Time.unscaledTime - lastCombatHitTime < combatGraceSeconds)
            return true;
        if (player == null)
            return false;

        Vector3 p = player.position;
        float r2 = combatEnemyRadius * combatEnemyRadius;
        var list = EnemyStance.Active;
        for (int i = 0; i < list.Count; i++)
        {
            EnemyStance s = list[i];
            if (s == null || !s.isActiveAndEnabled || !s.IsAggroActive)
                continue;
            if ((s.transform.position - p).sqrMagnitude <= r2)
                return true;
        }

        return false;
    }

    void HandleAnyDamage(Health victim, float amount, DamageHitContext context)
    {
        if (victim == null)
            return;
        bool playerHurt = victim.CompareTag("Player");
        bool playerHit = context.DamageSource != null && context.DamageSource.root.CompareTag("Player");
        if (playerHurt || playerHit)
            lastCombatHitTime = Time.unscaledTime;
    }

    void UpdateIdle()
    {
        if (player == null)
        {
            GameObject go = GameObject.FindWithTag("Player");
            player = go != null ? go.transform : null;
            hasLastPlayerPos = false;
            idleSeconds = 0f;
            if (player == null)
                return;
        }

        float dt = Time.deltaTime; // 止まっている間（ポーズ）は数えない
        Vector3 pos = player.position;
        if (!hasLastPlayerPos || dt <= 0f)
        {
            lastPlayerPos = pos;
            hasLastPlayerPos = true;
            return;
        }

        Vector3 delta = pos - lastPlayerPos;
        delta.y = 0f;
        float speed = delta.magnitude / dt;
        lastPlayerPos = pos;

        if (speed >= idleMoveThreshold || IsInCombat())
            idleSeconds = 0f;
        else
            idleSeconds += dt;
    }

    // ---------------------------------------------------------------- 進行

    void HandleStepCompleted(QuestInstance quest, int stepIndex)
    {
        if (quest == shownQuest && stepIndex == shownStep)
            pendingComplete = true;
    }

    void HandleLanguageChanged(GameLanguage _)
    {
        if (shownQuest != null && shownQuest.CurrentStep != null && !busy)
            stepLabel.text = shownQuest.CurrentStep.ResolveText();
        shownHeader = null; // 言語が変わったら見出しも作り直す
    }

    IEnumerator CoLoop()
    {
        while (true)
        {
            // ロード・演出の間は待つ（その間に入れ替わった分は、明けてから 1 回だけ見せる）
            while (IsBlocked())
            {
                // 見えないうちに終わった達成は演出しない（場面が変わっていることが多い）
                pendingComplete = false;
                yield return null;
            }

            if (pendingComplete)
            {
                pendingComplete = false;
                yield return CoComplete();
                continue;
            }

            QuestInstance current = QuestLog.GetCurrent();
            int step = current != null ? current.StepIndex : -1;
            if (current != shownQuest || step != shownStep)
            {
                if (current == null)
                {
                    shownQuest = null;
                    shownStep = -1;
                }
                else
                {
                    yield return CoAdded(current);
                }

                continue;
            }

            yield return null;
        }
    }

    IEnumerator CoAdded(QuestInstance quest)
    {
        busy = true;
        string text = quest.CurrentStep != null ? quest.CurrentStep.ResolveText() : "";

        // 何か出ていたら、文字だけ先に引っ込める
        if (visible > 0.05f && textGroup.alpha > 0.05f)
            yield return Animate(0.15f, t => textGroup.alpha = 1f - t);
        textGroup.alpha = 0f;

        shownQuest = quest;
        shownStep = quest.StepIndex;
        stepLabel.text = text;
        stepLabel.color = UiTheme.TextStrong;
        bullet.color = UiTheme.Brass;
        bullet.rectTransform.localScale = Vector3.one;
        strike.rectTransform.localScale = new Vector3(0f, 1f, 1f);
        burst.color = Color.clear;

        float bannerTotal = showCenterBanner ? 0.35f + bannerHoldSeconds + bannerFlySeconds : 0f;
        announceUntil = Time.unscaledTime + bannerTotal + announceSeconds;

        Play(addedClip, addedVolume);

        if (showCenterBanner)
        {
            landingReveal = 0f;
            yield return CoBannerAddedAndFly(text);
        }

        landingReveal = 1f;

        // 左の定位置に着地: ひし形がはじけて、文字の上を光が一筋走る
        textBlock.anchoredPosition = Vector2.zero;
        textGroup.alpha = 1f;
        Color burstColor = UiTheme.WithAlpha(UiTheme.BrassLight, 0.9f);
        float textWidth = Mathf.Min(stepLabel.preferredWidth, MaxTextWidth);
        yield return Animate(0.6f, t =>
        {
            float e = EaseOutCubic(t);
            if (!showCenterBanner)
            {
                textGroup.alpha = Mathf.Clamp01(t * 2.2f);
                textBlock.anchoredPosition = new Vector2(Mathf.Lerp(26f, 0f, e), 0f);
            }

            float pop = 1f + 0.7f * (1f - EaseOutBack(Mathf.Clamp01(t * 1.4f)));
            bullet.rectTransform.localScale = Vector3.one * pop;
            burst.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 2.8f, e);
            burst.color = UiTheme.WithAlpha(burstColor, burstColor.a * (1f - e));
            SetSweep(t, textWidth);
        });

        SetSweep(1f, textWidth);
        bullet.rectTransform.localScale = Vector3.one;
        burst.color = Color.clear;
        pulseUntil = Time.unscaledTime + bulletPulseSeconds;
        busy = false;
    }

    IEnumerator CoComplete()
    {
        busy = true;
        pulseUntil = -1f;
        bullet.rectTransform.localScale = Vector3.one;
        string text = stepLabel.text;
        // 線を引いてから次の目標が出て、さらに数秒見せる
        announceUntil = Time.unscaledTime + completeHoldSeconds + announceSeconds;

        // 中央にも「目標達成」を一瞬出す（左と同時に進める）
        Coroutine bannerRoutine = showCenterBanner ? StartCoroutine(CoBannerComplete(text)) : null;

        // パネルが出きるまで少し待つ（隠れていた状態から達成した場合）
        float wait = 0f;
        while (visible < 0.95f && wait < fadeSeconds + 0.1f)
        {
            wait += Time.unscaledDeltaTime;
            yield return null;
        }

        Play(completedClip, completedVolume);

        float textWidth = Mathf.Min(stepLabel.preferredWidth, MaxTextWidth);
        strike.rectTransform.sizeDelta = new Vector2(textWidth + 6f, 3f);
        Color from = UiTheme.TextStrong;
        Color to = UiTheme.WithAlpha(UiTheme.TextSub, 0.85f);

        yield return Animate(0.5f, t =>
        {
            float e = EaseOutCubic(t);
            strike.rectTransform.localScale = new Vector3(EaseInOutCubic(Mathf.Clamp01(t * 1.4f)), 1f, 1f);
            stepLabel.color = Color.Lerp(from, to, e);
            bullet.color = Color.Lerp(UiTheme.Brass, DoneColor, Mathf.Clamp01(t * 3f));
            float pop = 1f + 0.55f * Mathf.Sin(Mathf.Clamp01(t * 1.6f) * Mathf.PI);
            bullet.rectTransform.localScale = Vector3.one * pop;
            burst.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 3.4f, e);
            burst.color = UiTheme.WithAlpha(DoneColor, 0.95f * (1f - e));
        });

        bullet.rectTransform.localScale = Vector3.one;
        burst.color = Color.clear;

        float hold = Mathf.Max(0f, completeHoldSeconds - 0.5f);
        yield return new WaitForSecondsRealtime(hold);

        yield return Animate(0.2f, t => textGroup.alpha = 1f - t);

        // 中央の帯が残っていたら終わるまで待つ（次の目標の帯と重ならないように）
        if (bannerRoutine != null)
        {
            while (bannerGroup.alpha > 0.01f)
                yield return null;
        }

        // 次の目標はループが拾う。無ければこのまま消える
        shownQuest = null;
        shownStep = -1;
        busy = false;
    }

    // ---------------------------------------------------------------- 中央の帯

    /// <summary>サブクエスト（id が "sub." で始まる・2026-11-13 最初の部屋の「敵を倒せ」）は帯の見出しを変える。</summary>
    static bool IsSubQuest(QuestInstance q) => q != null && q.Id != null && q.Id.StartsWith("sub.", System.StringComparison.Ordinal);

    IEnumerator CoBannerAddedAndFly(string text)
    {
        ResetBanner(GameStrings.Get(IsSubQuest(shownQuest) ? "quest.banner.sub_new" : "quest.banner.new"), text, UiTheme.TextStrong);

        // 出る: 帯が横に開き、線が伸び、文字が少し上がりながら現れる
        yield return CoBannerIn();

        yield return new WaitForSecondsRealtime(bannerHoldSeconds);

        // 飛ぶ: 文字だけが縮みながら左の定位置へ。帯と線はその場で消える
        RectTransform textRt = bannerText.rectTransform;
        Vector3 startLocal = textRt.localPosition;
        float textWidth = Mathf.Min(stepLabel.preferredWidth, MaxTextWidth);
        Vector3 targetWorld = stepLabel.rectTransform.TransformPoint(
            new Vector3(textWidth * 0.5f, stepLabel.rectTransform.rect.height * 0.5f, 0f));
        float endScale = StepFontSize / BannerFontSize;

        yield return Animate(bannerFlySeconds, t =>
        {
            // 定位置は毎フレーム動いている（スライドイン中）ので、着地点も毎フレーム取り直す
            Vector3 targetLocal = banner.InverseTransformPoint(stepLabel.rectTransform.TransformPoint(
                new Vector3(textWidth * 0.5f, stepLabel.rectTransform.rect.height * 0.5f, 0f)));
            float e = EaseInOutCubic(t);
            // 少し弧を描かせる（真っ直ぐより「飛んでいった」と分かる）
            Vector3 p = Vector3.Lerp(startLocal, targetLocal, e);
            p.y += Mathf.Sin(e * Mathf.PI) * 40f;
            textRt.localPosition = p;
            textRt.localScale = Vector3.one * Mathf.Lerp(1f, endScale, e);
            bannerFrameGroup.alpha = 1f - Mathf.Clamp01(t * 2.5f);
            landingReveal = Mathf.Clamp01(t * 2.5f);
            bannerText.alpha = t < 0.85f ? 1f : Mathf.Lerp(1f, 0f, (t - 0.85f) / 0.15f);
        });

        bannerGroup.alpha = 0f;
        textRt.localPosition = startLocal;
        textRt.localScale = Vector3.one;
        bannerText.alpha = 1f;
    }

    IEnumerator CoBannerComplete(string text)
    {
        ResetBanner(GameStrings.Get(IsSubQuest(shownQuest) ? "quest.banner.sub_complete" : "quest.banner.complete"), text, UiTheme.WithAlpha(UiTheme.TextSub, 0.95f));
        bannerHeader.color = DoneColor;
        bannerGemLeft.color = bannerGemRight.color = DoneColor;

        yield return CoBannerIn();

        // 線を引く
        float w = Mathf.Min(bannerText.preferredWidth, BannerWidth - 160f);
        bannerStrike.rectTransform.sizeDelta = new Vector2(w + 10f, 4f);
        bannerStrike.rectTransform.anchoredPosition = new Vector2(-w * 0.5f - 5f, bannerText.rectTransform.anchoredPosition.y);
        yield return Animate(0.3f, t =>
            bannerStrike.rectTransform.localScale = new Vector3(EaseInOutCubic(t), 1f, 1f));

        yield return new WaitForSecondsRealtime(0.7f);
        yield return Animate(0.3f, t => bannerGroup.alpha = 1f - t);
        bannerGroup.alpha = 0f;
    }

    void ResetBanner(string header, string text, Color textColor)
    {
        banner.SetAsLastSibling();
        bannerHeader.text = header;
        bannerHeader.color = UiTheme.Brass;
        // 小見出しの両脇にひし形（左の定位置と同じ印）
        float half = bannerHeader.preferredWidth * 0.5f + 20f;
        float hy = bannerHeader.rectTransform.anchoredPosition.y;
        bannerGemLeft.rectTransform.anchoredPosition = new Vector2(-half, hy);
        bannerGemRight.rectTransform.anchoredPosition = new Vector2(half, hy);
        bannerGemLeft.color = bannerGemRight.color = UiTheme.Brass;
        bannerText.text = text;
        bannerText.color = textColor;
        bannerText.alpha = 1f;
        bannerText.rectTransform.localScale = Vector3.one;
        bannerStrike.rectTransform.localScale = new Vector3(0f, 1f, 1f);
        bannerFrameGroup.alpha = 1f;
        bannerGroup.alpha = 0f;
    }

    IEnumerator CoBannerIn()
    {
        RectTransform textRt = bannerText.rectTransform;
        Vector2 textBase = new Vector2(0f, -14f);
        yield return Animate(0.35f, t =>
        {
            float e = EaseOutCubic(t);
            bannerGroup.alpha = Mathf.Clamp01(t * 2.5f);
            bannerBand.rectTransform.localScale = new Vector3(Mathf.Lerp(0.55f, 1f, e), 1f, 1f);
            bannerLineTop.rectTransform.localScale = new Vector3(e, 1f, 1f);
            bannerLineBottom.rectTransform.localScale = new Vector3(e, 1f, 1f);
            textRt.anchoredPosition = textBase + new Vector2(0f, Mathf.Lerp(-16f, 0f, e));
        });
        textRt.anchoredPosition = textBase;
    }

    // ---------------------------------------------------------------- 共通

    void SetSweep(float t, float textWidth)
    {
        // 文字の左端から右端の先まで、細い光が一筋走る
        float x = Mathf.Lerp(TextLeft - 60f, TextLeft + textWidth + 40f, EaseInOutCubic(t));
        sweep.rectTransform.anchoredPosition = new Vector2(x, RowY - 4f);
        float a = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
        sweep.color = new Color(1f, 0.96f, 0.86f, 0.45f * a);
    }

    void Play(AudioClip clip, float volume)
    {
        if (clip != null && !IsBlocked())
            GameSfx.Play2D(clip, volume);
    }

    static IEnumerator Animate(float seconds, System.Action<float> step)
    {
        float t = 0f;
        while (t < seconds)
        {
            step(t / seconds);
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        step(1f);
    }

    static float EaseOutCubic(float t) { t = Mathf.Clamp01(t); return 1f - Mathf.Pow(1f - t, 3f); }
    static float EaseInOutCubic(float t) { t = Mathf.Clamp01(t); return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f; }
    static float EaseOutBack(float t)
    {
        t = Mathf.Clamp01(t);
        const float c1 = 1.70158f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
    }

    /// <summary>両端が透明で中央が濃い横長の帯。</summary>
    static Sprite FadeBoth
    {
        get
        {
            if (s_fadeBoth != null)
                return s_fadeBoth;
            const int w = 128;
            var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false)
            {
                name = "QuestHud_FadeBoth",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.32f));
                tex.SetPixel(x, 0, new Color(1f, 1f, 1f, a));
            }

            tex.Apply();
            s_fadeBoth = Sprite.Create(tex, new Rect(0, 0, w, 1), new Vector2(0.5f, 0.5f), 100f);
            return s_fadeBoth;
        }
    }

    // ---------------------------------------------------------------- 組み立て（左の定位置）

    void Build()
    {
        var root = (RectTransform)transform;
        group = GetComponent<CanvasGroup>();
        if (group == null)
            group = gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        for (int i = root.childCount - 1; i >= 0; i--)
            Destroy(root.GetChild(i).gameObject);

        content = NewRect("Content", root, Vector2.zero, new Vector2(Width, Height));

        // 地: 左が濃く右へ抜ける帯。明るい場所でも沈まないように濃いめ
        Image backdrop = NewImage("Backdrop", content, Vector2.zero, new Vector2(Width, Height));
        backdrop.sprite = UiTheme.FadeRight;
        backdrop.color = UiTheme.WithAlpha(UiTheme.Ink, 0.84f);

        // 左の真鍮の縦線
        Image accent = NewImage("Accent", content, new Vector2(0f, 10f), new Vector2(4f, Height - 20f));
        accent.color = UiTheme.Brass;

        // 小見出しは上に 10 ほど余白を取る
        headerLabel = NewLabel("Header", content, new Vector2(TextLeft - 32f, 56f), new Vector2(MaxTextWidth, 28f));
        UiTheme.StyleBody(headerLabel, UiTheme.Brass, bold: true);
        headerLabel.fontSize = 18f;
        headerLabel.characterSpacing = 8f;
        headerLabel.text = GameStrings.Get("quest.header");

        // ひし形と波紋
        burst = NewImage("Burst", content, new Vector2(BulletX, RowY + 20f), new Vector2(17f, 17f), centerPivot: true);
        burst.sprite = UiTheme.DiamondFrame;
        burst.color = Color.clear;
        bullet = NewImage("Bullet", content, new Vector2(BulletX, RowY + 20f), new Vector2(16f, 16f), centerPivot: true);
        bullet.sprite = UiTheme.Diamond;
        bullet.color = UiTheme.Brass;
        if (bullet.sprite == null)
        {
            bullet.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            burst.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }

        // 文字
        textBlock = NewRect("TextBlock", content, Vector2.zero, new Vector2(Width, Height));
        textGroup = textBlock.gameObject.AddComponent<CanvasGroup>();
        textGroup.alpha = 0f;

        stepLabel = NewLabel("Step", textBlock, new Vector2(TextLeft, RowY), new Vector2(MaxTextWidth, 40f));
        UiTheme.StyleBody(stepLabel, UiTheme.TextStrong, bold: true);
        stepLabel.fontSize = StepFontSize;

        strike = NewImage("Strike", textBlock, new Vector2(TextLeft - 3f, RowY + 19f), new Vector2(10f, 3f));
        strike.rectTransform.pivot = new Vector2(0f, 0.5f);
        strike.color = UiTheme.WithAlpha(DoneColor, 0.95f);
        strike.rectTransform.localScale = new Vector3(0f, 1f, 1f);

        // 文字の上を走る光（帯の中だけに切り抜く）
        RectTransform clip = NewRect("SweepClip", content, Vector2.zero, new Vector2(Width, Height));
        clip.gameObject.AddComponent<RectMask2D>();
        sweep = NewImage("Sweep", clip, new Vector2(-200f, RowY - 4f), new Vector2(70f, 48f));
        sweep.sprite = FadeBoth;
        sweep.color = Color.clear;
        sweep.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -18f);
    }

    // ---------------------------------------------------------------- 組み立て（中央の帯）

    void BuildBanner()
    {
        var canvasRoot = transform.parent as RectTransform;
        if (canvasRoot == null)
            canvasRoot = (RectTransform)transform;

        var go = new GameObject("QuestCenterBanner", typeof(RectTransform), typeof(CanvasGroup));
        banner = (RectTransform)go.transform;
        banner.SetParent(canvasRoot, false);
        banner.anchorMin = banner.anchorMax = new Vector2(0.5f, 0.5f);
        banner.pivot = new Vector2(0.5f, 0.5f);
        banner.anchoredPosition = new Vector2(0f, bannerY);
        banner.sizeDelta = new Vector2(BannerWidth, BannerHeight);
        bannerGroup = go.GetComponent<CanvasGroup>();
        bannerGroup.alpha = 0f;
        bannerGroup.blocksRaycasts = false;
        bannerGroup.interactable = false;

        // 帯・線・見出し（飛ぶときにまとめて消す）
        var frame = new GameObject("Frame", typeof(RectTransform), typeof(CanvasGroup));
        var frameRt = (RectTransform)frame.transform;
        frameRt.SetParent(banner, false);
        frameRt.anchorMin = Vector2.zero;
        frameRt.anchorMax = Vector2.one;
        frameRt.offsetMin = frameRt.offsetMax = Vector2.zero;
        bannerFrameGroup = frame.GetComponent<CanvasGroup>();

        bannerBand = NewCentered("Band", frameRt, Vector2.zero, new Vector2(BannerWidth, BannerHeight));
        bannerBand.sprite = FadeBoth;
        bannerBand.color = UiTheme.WithAlpha(UiTheme.Ink, 0.8f);

        bannerLineTop = NewCentered("LineTop", frameRt, new Vector2(0f, BannerHeight * 0.5f - 6f), new Vector2(600f, 2f));
        bannerLineTop.sprite = FadeBoth;
        bannerLineTop.color = UiTheme.WithAlpha(UiTheme.Brass, 0.9f);
        bannerLineBottom = NewCentered("LineBottom", frameRt, new Vector2(0f, -BannerHeight * 0.5f + 6f), new Vector2(600f, 2f));
        bannerLineBottom.sprite = FadeBoth;
        bannerLineBottom.color = UiTheme.WithAlpha(UiTheme.Brass, 0.9f);

        bannerHeader = NewCenteredLabel("Header", frameRt, new Vector2(0f, 34f), new Vector2(600f, 30f));
        UiTheme.StyleBody(bannerHeader, UiTheme.Brass, bold: true);
        bannerHeader.fontSize = 20f;
        bannerHeader.characterSpacing = 12f;

        bannerGemLeft = NewCentered("GemLeft", frameRt, new Vector2(-120f, 34f), new Vector2(9f, 9f));
        bannerGemRight = NewCentered("GemRight", frameRt, new Vector2(120f, 34f), new Vector2(9f, 9f));
        foreach (Image gem in new[] { bannerGemLeft, bannerGemRight })
        {
            gem.sprite = UiTheme.Diamond;
            if (gem.sprite == null)
                gem.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }

        bannerText = NewCenteredLabel("Text", banner, new Vector2(0f, -14f), new Vector2(BannerWidth - 120f, 60f));
        UiTheme.StyleBody(bannerText, UiTheme.TextStrong, bold: true);
        bannerText.fontSize = BannerFontSize;

        bannerStrike = NewCentered("Strike", banner, new Vector2(0f, -14f), new Vector2(10f, 4f));
        bannerStrike.rectTransform.pivot = new Vector2(0f, 0.5f);
        bannerStrike.color = UiTheme.WithAlpha(DoneColor, 0.95f);
        bannerStrike.rectTransform.localScale = new Vector3(0f, 1f, 1f);
    }

    static Image NewCentered(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.AddComponent<Image>();
        img.raycastTarget = false;
        return img;
    }

    static TextMeshProUGUI NewCenteredLabel(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var label = go.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        return label;
    }

    static RectTransform NewRect(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    static Image NewImage(string name, RectTransform parent, Vector2 pos, Vector2 size, bool centerPivot = false)
    {
        RectTransform rt = NewRect(name, parent, pos, size);
        if (centerPivot)
        {
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
        }

        var img = rt.gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        return img;
    }

    static TextMeshProUGUI NewLabel(string name, RectTransform parent, Vector2 pos, Vector2 size)
    {
        RectTransform rt = NewRect(name, parent, pos, size);
        var label = rt.gameObject.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        // Ellipsis にすると、行の高さが枠より高い書体（Zen Kaku）では行ごと消える。はみ出しを許す
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        // outlineWidth は使わない。マテリアルの複製が動的フォントのアトラス更新に
        // 追いつかず、文字化けする（2026-10-09 確認）。
        return label;
    }
}
