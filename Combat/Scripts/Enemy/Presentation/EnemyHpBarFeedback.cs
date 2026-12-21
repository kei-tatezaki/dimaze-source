using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 敵の頭上 HP バーに「手応え」を足す。<see cref="EnemyWorldHealthBar"/> が自動で付けて <see cref="Bind"/> する。
///
/// <para>
/// <b>本体は即座に減らし、削れた分は後ろの残像帯がじわっと追いかける。</b>
/// 以前は Health が本体そのものを 1 秒かけて減らしていたため、コンボ中は
/// 「今いくつ残っているか」と「さっきいくら削ったか」が同じ帯に混ざって読めなかった。
/// 役を分けると、本体の端 = 今の HP、残像帯の長さ = 今の連撃で削った量、になる。
/// 残像帯は被弾のたびに待ち時間がリセットされるので、連撃中は伸び続け、手が止まってから引く。
/// </para>
///
/// <para>
/// 被弾の瞬間はバーを白く光らせて揺らす。揺れ幅は「その一撃で削った割合」で大きくなるので、
/// 重い一撃ほど揺れる。時間はすべて unscaled（ヒットストップ中も止まらない）。
/// </para>
///
/// <para>
/// 表示の出し入れ：一度も殴られていない敵のバーは隠しておき、初被弾かロックオンで出す。
/// しばらく殴られなければ薄くする（満タンに戻っていれば消す）。敵が多い場面で頭上が散らからないように。
/// 撃破時は即座に消さず、残像帯が 0 まで流れきってからフェードアウトする。
/// </para>
///
/// <para>
/// 残像帯とフラッシュは、実行時に Slider の Fill を真似た Image を Fill Area に差し込んで作る。
/// プレハブ側に何かを置く必要はない（Banja / Beholder / Spider / TrainingDummy 共通で動く）。
/// 値を変えたい敵だけ、このコンポーネントを敵ルートに置いて Inspector で調整する。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(30)]
public class EnemyHpBarFeedback : MonoBehaviour
{
    [Header("残像帯（削られた分）")]
    [SerializeField] bool enableChip = true;
    [Tooltip("残像帯の色。生成り（UiTheme.HpResidue と同じ）。本体より薄く。")]
    [SerializeField] Color chipColor = new Color(0.941f, 0.839f, 0.643f, 0.85f);
    [Tooltip("削れた直後だけ帯をこの色で光らせ、chipColor へ戻す。")]
    [SerializeField] Color chipFreshColor = new Color(1f, 1f, 1f, 1f);
    [SerializeField, Min(0f)] float chipFreshSeconds = 0.15f;
    [Tooltip("最後の被弾から帯が引き始めるまでの待ち（秒）。連撃中は毎回リセットされる。")]
    [SerializeField, Min(0f)] float chipHoldSeconds = 0.45f;
    [Tooltip("帯が引く最低速度（バー全長に対する割合／秒）。")]
    [SerializeField, Min(0.05f)] float chipDrainPerSecond = 0.6f;
    [Tooltip("残りの差に比例した追加速度。大きく削ったときほど最初は速く引き、最後はゆっくり収まる。")]
    [SerializeField, Min(0f)] float chipDrainCatchUp = 3f;

    [Header("目盛り・先端（EnemyHpBarSkin 適用時のみ）")]
    [Tooltip("バーをこの数に区切る目盛りを入れる。0〜1 で無し。")]
    [SerializeField, Min(0)] int tickSegments = 4;
    [SerializeField] bool showTicks = true;
    [SerializeField, Min(0.1f)] float tickWidth = 0.7f;
    [Tooltip("帯の先端に細い光の線を入れる。")]
    [SerializeField] bool showLeadingEdge = true;
    [SerializeField, Min(0.1f)] float leadingEdgeWidth = 1.2f;

    [Header("被弾フラッシュ")]
    [SerializeField] bool enableFlash = true;
    [SerializeField] Color flashColor = new Color(1f, 0.95f, 0.85f, 0.9f);
    [SerializeField, Min(0.01f)] float flashSeconds = 0.12f;

    [Header("被弾の揺れ")]
    [SerializeField] bool enableShake = true;
    [Tooltip("小さい一撃の揺れ幅（バーの高さに対する倍率）。")]
    [SerializeField, Min(0f)] float shakeMinHeights = 0.25f;
    [Tooltip("重い一撃の揺れ幅（バーの高さに対する倍率）。")]
    [SerializeField, Min(0f)] float shakeMaxHeights = 1.0f;
    [Tooltip("一撃でこの割合以上削ると最大の揺れになる。")]
    [SerializeField, Range(0.01f, 1f)] float shakeFullDamageRatio = 0.2f;
    [SerializeField, Min(0.01f)] float shakeSeconds = 0.2f;

    [Header("表示の出し入れ")]
    [Tooltip("ON: 戦闘に入っていない敵のバーは隠す（気づかれた・殴った・ロックオンのどれかで出る）。OFF: 常に表示。")]
    [SerializeField] bool hideUntilEngaged = true;
    [Tooltip("敵がプレイヤーに気づいている間（EnemyStance.IsAggroActive。頭上の「!」と同じ条件）は表示する。"
        + "気づかれなくなったら、殴られなかったときと同じく idleFadeDelay 後に薄くなる。")]
    [SerializeField] bool showWhenNoticed = true;
    [Tooltip("常に表示する。ボス（BossScreenHealthBar 付き）は自動で ON。")]
    [SerializeField] bool alwaysShow;
    [Tooltip("プレイヤーのロックオン対象になっている間は常に表示する。")]
    [SerializeField] bool showWhenFocused = true;
    [Tooltip("最後の被弾からこの秒数で薄くする。0 以下で薄くしない。")]
    [SerializeField] float idleFadeDelay = 6f;
    [Tooltip("薄くしたときの不透明度（HP が減っている敵）。満タンに戻っている敵は 0 にする。")]
    [SerializeField, Range(0f, 1f)] float idleAlphaDamaged = 0.35f;
    [SerializeField, Min(0.01f)] float fadeInSeconds = 0.08f;
    [SerializeField, Min(0.01f)] float fadeOutSeconds = 0.6f;

    [Header("撃破時")]
    [Tooltip("撃破の一撃から残像帯が流れ始めるまでの待ち（秒）。")]
    [SerializeField, Min(0f)] float deathHoldSeconds = 0.18f;
    [SerializeField, Min(0.05f)] float deathDrainPerSecond = 2.2f;
    [SerializeField, Min(0.01f)] float deathFadeSeconds = 0.25f;

    const float Epsilon = 0.0005f;

    Health health;
    Slider slider;
    RectTransform sliderRect;
    RectTransform fillRect;
    Image fillImage;
    RectTransform chipRect;
    Image chipImage;
    RectTransform flashRect;
    Image flashImage;
    RectTransform edgeRect;
    Image edgeImage;
    CanvasGroup canvasGroup;
    Vector2 baseAnchoredPos;

    float chip;
    float lastActual;
    float holdTimer;
    float freshTimer;
    float flashTimer;
    float shakeTimer;
    float shakeAmp;
    float lastHitTime = float.NegativeInfinity;
    bool engaged;
    float alpha = 1f;

    bool dying;
    bool deathFading;
    Action deathFinished;

    EnemyStance stance;

    static PlayerCombatFocus s_focus;
    static float s_nextFocusLookup;

    public bool IsBound => health != null && slider != null;

    /// <summary>
    /// <see cref="EnemyWorldHealthBar"/> から呼ぶ。HP 本体の Slider と Health を渡す。
    /// <paramref name="fadeRoot"/> は出し入れでまとめて薄くする範囲（既定は HP の Slider だけ）。
    /// バーの Canvas を渡すと、ダウンゲージも一緒に消える（HP だけ隠れて空のダウンゲージが浮くのを防ぐ）。
    /// </summary>
    public void Bind(Health targetHealth, Slider hpSlider, GameObject fadeRoot = null)
    {
        if (targetHealth == null || hpSlider == null)
            return;
        if (health == targetHealth && slider == hpSlider)
            return;

        health = targetHealth;
        slider = hpSlider;
        sliderRect = slider.transform as RectTransform;
        fillRect = slider.fillRect;
        fillImage = fillRect != null ? fillRect.GetComponent<Image>() : null;

        // 本体は実 HP を即座に表示（減っていく演出は残像帯が担当）
        health.HpBarShowsActualHealth = true;
        health.OnRevive.AddListener(OnHealthRevived);

        stance = health.GetComponent<EnemyStance>();
        if (stance == null)
            stance = health.GetComponentInParent<EnemyStance>();
        if (stance == null)
            stance = health.GetComponentInChildren<EnemyStance>(true);

        if (health.GetComponentInParent<BossScreenHealthBar>() != null
            || health.GetComponentInChildren<BossScreenHealthBar>(true) != null)
            alwaysShow = true;

        GameObject fadeTarget = fadeRoot != null ? fadeRoot : slider.gameObject;
        canvasGroup = fadeTarget.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
            canvasGroup = fadeTarget.AddComponent<CanvasGroup>();
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        if (sliderRect != null)
            baseAnchoredPos = sliderRect.anchoredPosition;

        if (fillRect != null)
        {
            bool skinned = EnemyHpBarSkin.IsSkinned(slider);

            if (enableChip && chipImage == null)
            {
                chipImage = CreateLayer("HpChipResidue", LayerOrder.BehindFill, out chipRect);
                // 色焼き込みの無い濃淡グラデを使い、chipColor で色を乗せる
                if (skinned)
                    UseFlatSprite(chipImage, EnemyHpBarSkin.ShadeSprite);
            }

            if (skinned && showTicks)
                CreateTicks();

            if (skinned && showLeadingEdge && edgeImage == null)
            {
                edgeImage = CreateLayer("HpLeadingEdge", LayerOrder.Front, out edgeRect);
                UseFlatSprite(edgeImage, null);
                edgeImage.color = EnemyHpBarSkin.EdgeColor;
            }

            if (enableFlash && flashImage == null)
            {
                flashImage = CreateLayer("HpHitFlash", LayerOrder.Front, out flashRect);
                if (skinned)
                    UseFlatSprite(flashImage, null);
            }
        }

        lastActual = health.HealthRatio01;
        chip = lastActual;
        engaged = alwaysShow || !hideUntilEngaged || lastActual < 1f - Epsilon;
        alpha = engaged ? 1f : 0f;
        ApplyAlpha();
        ApplyLayers();
    }

    /// <summary>撃破時。残像帯を 0 まで流しきってからフェードし、終わったら <paramref name="onFinished"/> を呼ぶ。</summary>
    public void PlayDeathSequence(Action onFinished)
    {
        if (!IsBound || !isActiveAndEnabled)
        {
            onFinished?.Invoke();
            return;
        }

        dying = true;
        deathFading = false;
        deathFinished = onFinished;
        engaged = true;
        holdTimer = Mathf.Max(holdTimer, deathHoldSeconds);
        // 満タンから一撃で倒した場合でも、流れる帯を見せる
        alpha = 1f;
        ApplyAlpha();
    }

    enum LayerOrder { BehindFill, Front }

    static void UseFlatSprite(Image image, Sprite sprite)
    {
        image.sprite = sprite;
        image.type = Image.Type.Simple;
    }

    void CreateTicks()
    {
        int count = Mathf.Clamp(tickSegments, 0, 20);
        for (int i = 1; i < count; i++)
        {
            Image tick = CreateLayer("HpTick", LayerOrder.Front, out RectTransform rect);
            UseFlatSprite(tick, null);
            tick.enabled = true;
            tick.color = EnemyHpBarSkin.TickColor;
            float x = i / (float)count;
            rect.anchorMin = new Vector2(x, 0f);
            rect.anchorMax = new Vector2(x, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(-tickWidth * 0.5f, 0f);
            rect.offsetMax = new Vector2(tickWidth * 0.5f, 0f);
        }
    }

    Image CreateLayer(string objectName, LayerOrder order, out RectTransform rect)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = fillRect.gameObject.layer;
        rect = (RectTransform)go.transform;
        rect.SetParent(fillRect.parent, false);
        if (order == LayerOrder.BehindFill)
            rect.SetSiblingIndex(fillRect.GetSiblingIndex());
        else
            rect.SetAsLastSibling();
        rect.localScale = fillRect.localScale;

        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        if (fillImage != null)
        {
            image.sprite = fillImage.sprite;
            image.type = fillImage.type;
            image.fillMethod = fillImage.fillMethod;
            image.fillOrigin = fillImage.fillOrigin;
            image.pixelsPerUnitMultiplier = fillImage.pixelsPerUnitMultiplier;
        }

        image.enabled = false;
        return image;
    }

    void LateUpdate()
    {
        if (!IsBound)
            return;

        float dt = Time.unscaledDeltaTime;
        float actual = health.HealthRatio01;

        if (actual < lastActual - Epsilon)
            OnDamaged(lastActual - actual);
        else if (actual > lastActual + Epsilon && chip < actual)
            chip = actual;
        lastActual = actual;

        TickChip(actual, dt);
        TickFlash(dt);
        TickShake(dt);
        TickVisibility(actual, dt);
        ApplyLayers();
    }

    void OnDamaged(float damageRatio)
    {
        engaged = true;
        lastHitTime = Time.unscaledTime;
        holdTimer = dying ? Mathf.Max(holdTimer, deathHoldSeconds) : chipHoldSeconds;
        freshTimer = chipFreshSeconds;

        if (enableFlash)
            flashTimer = flashSeconds;

        if (enableShake && sliderRect != null)
        {
            float t = Mathf.Clamp01(damageRatio / Mathf.Max(0.01f, shakeFullDamageRatio));
            float height = Mathf.Max(1f, sliderRect.rect.height);
            float amp = Mathf.Lerp(shakeMinHeights, shakeMaxHeights, t) * height;
            // 揺れている最中の追撃は、強い方を採る
            if (shakeTimer <= 0f || amp >= shakeAmp * (shakeTimer / shakeSeconds))
                shakeAmp = amp;
            shakeTimer = shakeSeconds;
        }
    }

    void TickChip(float actual, float dt)
    {
        if (chip < actual)
            chip = actual;

        if (freshTimer > 0f)
            freshTimer -= dt;

        if (holdTimer > 0f)
        {
            holdTimer -= dt;
            return;
        }

        if (chip <= actual)
            return;

        float speed = dying
            ? deathDrainPerSecond
            : chipDrainPerSecond + (chip - actual) * chipDrainCatchUp;
        chip = Mathf.MoveTowards(chip, actual, speed * dt);
    }

    void TickFlash(float dt)
    {
        if (flashTimer > 0f)
            flashTimer -= dt;
    }

    void TickShake(float dt)
    {
        if (sliderRect == null)
            return;

        if (shakeTimer <= 0f)
            return;

        shakeTimer -= dt;
        if (shakeTimer <= 0f)
        {
            sliderRect.anchoredPosition = baseAnchoredPos;
            return;
        }

        float k = shakeTimer / shakeSeconds;
        Vector2 r = UnityEngine.Random.insideUnitCircle;
        // 横に大きく、縦は控えめ。減衰は二乗で、最初の数フレームに寄せる
        Vector2 offset = new Vector2(r.x, r.y * 0.5f) * (shakeAmp * k * k);
        sliderRect.anchoredPosition = baseAnchoredPos + offset;
    }

    void TickVisibility(float actual, float dt)
    {
        if (canvasGroup == null)
            return;

        if (dying)
        {
            if (!deathFading && chip <= actual + Epsilon && holdTimer <= 0f)
                deathFading = true;

            if (deathFading)
            {
                alpha = Mathf.MoveTowards(alpha, 0f, dt / deathFadeSeconds);
                ApplyAlpha();
                if (alpha <= 0f)
                    FinishDeath();
            }

            return;
        }

        // 気づかれている間は「今殴られている」のと同じ扱い。気づかれなくなった時刻から薄くなるまでを数える
        if (showWhenNoticed && stance != null && stance.IsAggroActive)
        {
            engaged = true;
            lastHitTime = Time.unscaledTime;
        }

        float target = 1f;
        if (hideUntilEngaged && !alwaysShow)
        {
            bool focused = showWhenFocused && IsFocusedByPlayer();
            bool recentlyHit = idleFadeDelay <= 0f || Time.unscaledTime - lastHitTime < idleFadeDelay;

            if (focused || (engaged && recentlyHit) || chip > actual + Epsilon)
                target = 1f;
            else if (!engaged)
                target = 0f;
            else
                target = actual >= 1f - Epsilon ? 0f : idleAlphaDamaged;
        }

        float duration = target > alpha ? fadeInSeconds : fadeOutSeconds;
        alpha = Mathf.MoveTowards(alpha, target, dt / duration);
        ApplyAlpha();
    }

    void ApplyAlpha()
    {
        if (canvasGroup != null)
            canvasGroup.alpha = alpha * NearCameraFactor();
    }

    [Header("カメラの手前に来たとき（2026-10-27）")]
    [Tooltip("ON: 敵がカメラと主人公の間に入ってカメラに近づいたら、HP バーを薄くする。"
        + "カメラのすぐ前でバーが画面いっぱいに広がり、技の枠や敵そのものを隠していたため。")]
    [SerializeField] bool fadeWhenNearCamera = true;

    [Tooltip("カメラ→主人公の距離に対する割合。バーがこれより手前なら完全に消す。")]
    [SerializeField, Range(0f, 1f)] float nearHiddenRatio = 0.45f;

    [Tooltip("カメラ→主人公の距離に対する割合。バーがこれより手前から薄くし始める。")]
    [SerializeField, Range(0f, 1.2f)] float nearFadeStartRatio = 0.9f;

    float nearFactor = 1f;
    static Transform s_player;

    float NearCameraFactor()
    {
        if (!fadeWhenNearCamera || alwaysShow || canvasGroup == null)
            return 1f;

        Camera cam = Camera.main;
        if (cam == null)
            return 1f;

        if (s_player == null)
        {
            GameObject go = GameObject.FindWithTag("Player");
            s_player = go != null ? go.transform : null;
        }

        float target = 1f;
        if (s_player != null)
        {
            Vector3 camPos = cam.transform.position;
            float toPlayer = Vector3.Distance(camPos, s_player.position + Vector3.up);
            float toBar = Vector3.Distance(camPos, canvasGroup.transform.position);
            if (toPlayer > 0.01f)
                target = Mathf.InverseLerp(toPlayer * nearHiddenRatio, toPlayer * nearFadeStartRatio, toBar);
        }

        nearFactor = Mathf.MoveTowards(nearFactor, target, Time.unscaledDeltaTime * 6f);
        return nearFactor;
    }

    void ApplyLayers()
    {
        if (chipImage != null)
        {
            bool show = chip > lastActual + Epsilon;
            chipImage.enabled = show;
            if (show)
            {
                float fresh = chipFreshSeconds > 0f ? Mathf.Clamp01(freshTimer / chipFreshSeconds) : 0f;
                chipImage.color = Color.Lerp(chipColor, chipFreshColor, fresh);
                SyncLayerToValue(chipRect, chipImage, chip);
            }
        }

        if (edgeImage != null)
        {
            float v = slider.normalizedValue;
            bool horizontal = slider.direction == Slider.Direction.LeftToRight
                || slider.direction == Slider.Direction.RightToLeft;
            bool show = horizontal && v > 0.004f && v < 0.996f;
            edgeImage.enabled = show;
            if (show)
            {
                bool reverse = slider.direction == Slider.Direction.RightToLeft;
                float x = reverse ? 1f - v : v;
                edgeRect.anchorMin = new Vector2(x, 0f);
                edgeRect.anchorMax = new Vector2(x, 1f);
                // 帯の内側に収める（はみ出すとトラックの上で浮いて見える）
                edgeRect.offsetMin = new Vector2(reverse ? 0f : -leadingEdgeWidth, 0f);
                edgeRect.offsetMax = new Vector2(reverse ? leadingEdgeWidth : 0f, 0f);
                Color c = EnemyHpBarSkin.EdgeColor;
                c.a *= fillImage != null ? fillImage.color.a : 1f;
                edgeImage.color = c;
            }
        }

        if (flashImage != null)
        {
            bool show = flashTimer > 0f && slider.normalizedValue > Epsilon;
            flashImage.enabled = show;
            if (show)
            {
                float k = Mathf.Clamp01(flashTimer / flashSeconds);
                Color c = flashColor;
                c.a *= k * k;
                flashImage.color = c;
                SyncLayerToValue(flashRect, flashImage, slider.normalizedValue);
            }
        }
    }

    /// <summary>Slider が Fill に対して行う配置（UnityEngine.UI.Slider.UpdateVisuals）を真似る。</summary>
    void SyncLayerToValue(RectTransform rect, Image image, float value01)
    {
        if (rect == null || fillRect == null)
            return;

        bool horizontal = slider.direction == Slider.Direction.LeftToRight
            || slider.direction == Slider.Direction.RightToLeft;
        bool reverse = slider.direction == Slider.Direction.RightToLeft
            || slider.direction == Slider.Direction.TopToBottom;
        int axis = horizontal ? 0 : 1;

        Vector2 anchorMin = Vector2.zero;
        Vector2 anchorMax = Vector2.one;

        if (image.type == Image.Type.Filled)
        {
            image.fillAmount = value01;
        }
        else if (reverse)
        {
            anchorMin[axis] = 1f - value01;
        }
        else
        {
            anchorMax[axis] = value01;
        }

        rect.pivot = fillRect.pivot;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = fillRect.offsetMin;
        rect.offsetMax = fillRect.offsetMax;
    }

    bool IsFocusedByPlayer()
    {
        if (s_focus == null && Time.unscaledTime >= s_nextFocusLookup)
        {
            s_focus = FindFirstObjectByType<PlayerCombatFocus>();
            s_nextFocusLookup = Time.unscaledTime + 1f;
        }

        if (s_focus == null)
            return false;

        Transform target = s_focus.CurrentFocusTarget;
        return target != null && (target == transform || target.IsChildOf(transform));
    }

    void FinishDeath()
    {
        if (!dying)
            return;

        dying = false;
        deathFading = false;
        ResetShake();
        Action callback = deathFinished;
        deathFinished = null;
        callback?.Invoke();
    }

    void OnHealthRevived()
    {
        dying = false;
        deathFading = false;
        deathFinished = null;
        lastActual = health != null ? health.HealthRatio01 : 1f;
        chip = lastActual;
        holdTimer = freshTimer = flashTimer = 0f;
        ResetShake();
    }

    void ResetShake()
    {
        shakeTimer = 0f;
        if (sliderRect != null)
            sliderRect.anchoredPosition = baseAnchoredPos;
    }

    void OnDisable()
    {
        ResetShake();
        // 撃破演出の途中で敵ごと無効化された場合も、バーを隠す処理は必ず通す
        if (dying)
            FinishDeath();
    }

    void OnDestroy()
    {
        if (health != null)
        {
            health.OnRevive.RemoveListener(OnHealthRevived);
            health.HpBarShowsActualHealth = false;
        }
    }
}
