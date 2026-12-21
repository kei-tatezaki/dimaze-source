using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// プレイヤーのスタミナを Main Canvas の PlayerPanel 上、HP バーの下段（旧マナ枠）に表示する。
/// 表示の作りは <see cref="PlayerHpGaugeHud"/> に合わせてある。
/// </summary>
[DisallowMultipleComponent]
public class PlayerStaminaGaugeHud : MonoBehaviour
{
    const float BindTimeoutSeconds = 12f;

    [Header("UI（Inspector でドラッグ推奨）")]
    [SerializeField] ShapedGradientGaugeImage gaugeImage;
    [Tooltip("バーの土台・ゲージ・枠線をまとめた親。横スケールで長さを変える。")]
    [SerializeField] RectTransform barRoot;

    [Header("未割当時の検索名")]
    [SerializeField] string gaugeObjectName = "StaminaGauge";
    [SerializeField] string barRootObjectName = "StaminaSlider";

    // 色は UiTheme：満タン＝緑青、枯渇＝琥珀。
    static Color fullColor => UiTheme.Stamina;
    static Color lowColor => UiTheme.Danger;   // 2026-10-18 本体が黄色になったので、少ない時は赤寄りに（元: UiTheme.Amber）

    [Header("色")]
    [Tooltip("この割合以下で lowColor へ寄せる。")]
    [SerializeField, Range(0.05f, 0.9f)] float lowThreshold = 0.25f;

    [Header("追従")]
    [Tooltip("表示値が実値へ追いつく速さ。0 で即時。")]
    [SerializeField, Min(0f)] float smoothSpeed = 14f;

    [Header("消費時の発光")]
    [SerializeField] bool enableDrainFlash = true;
    static Color flashColor => UiTheme.StaminaLight;
    [Tooltip("減った量1.0ぶんに対する発光の強さ。回避など一気に減るほど強く光る。")]
    [SerializeField, Min(0f)] float flashGain = 6f;
    [Tooltip("ダッシュ中のように少しずつ減り続ける間、最低限保つ発光の強さ。")]
    [SerializeField, Range(0f, 1f)] float sustainedDrainFlash = 0.35f;
    [Tooltip("発光が消えるまでの時間（秒）。")]
    [SerializeField, Min(0.02f)] float flashFadeSeconds = 0.25f;
    [Tooltip("発光の最大の強さ。1 で完全に flashColor。")]
    [SerializeField, Range(0f, 1f)] float flashMax = 0.85f;

    [Header("最大スタミナに応じたバー長")]
    [Tooltip("最大スタミナが増えるとバーが横に伸びる。")]
    [SerializeField] bool scaleBarLengthWithMaxStamina = true;
    [Tooltip("この最大スタミナのとき minLengthScale になる（＝素の長さ）。")]
    [SerializeField, Min(1f)] float referenceMaxStamina = 100f;
    [Tooltip("素の状態のバー長倍率。1 未満にすると既定より短く始まる。")]
    [SerializeField, Range(0.3f, 2f)] float minLengthScale = 0.82f;
    [Tooltip("伸びの強さ。対数なので頭打ちが無い＝どこまでも伸び続ける。\n"
             + "上げるとどの段階でも伸び幅が大きくなる。")]
    [SerializeField, Min(0.01f)] float lengthGrowthRate = 0.5f;
    [Tooltip("序盤の伸びやすさ。この量だけ増えたところで lengthGrowthRate×ln2 ぶん伸びる。\n"
             + "小さくすると序盤から一気に伸び、大きくすると立ち上がりが緩やかになる。")]
    [SerializeField, Min(1f)] float lengthGrowthSoftness = 150f;
    [Tooltip("画面外へはみ出さないための安全弁。通常の強化では到達しない値にしておくこと。")]
    [SerializeField, Range(1f, 8f)] float hardMaxLengthScale = 4f;
    [Tooltip("長さが変わるときの追従速度。0 で即時。")]
    [SerializeField, Min(0f)] float lengthLerpSpeed = 6f;

    [Header("HP バーを追い越したときの過充填演出")]
    [Tooltip("バーが HP バーより長くなったら、色を熱くして『やりすぎ』を見せる。")]
    [SerializeField] bool enableOverchargeTint = true;
    [Tooltip("HP バーと同じ長さになる倍率。ここを超えた分が過充填として扱われる。")]
    [SerializeField, Range(0.5f, 3f)] float hpBarLengthScale = 1.17f;
    [Tooltip("この倍率ぶん超えたところで過充填の色が最大になる。")]
    [SerializeField, Min(0.05f)] float overchargeSpan = 0.9f;
    static Color overchargeColor => UiTheme.Overcharge;
    [Tooltip("過充填の色の混ざる強さ。1 で完全に overchargeColor。")]
    [SerializeField, Range(0f, 1f)] float overchargeMax = 0.55f;

    [Header("消費中の一時拡大")]
    [Tooltip("スタミナを使っている間だけバー全体を少し大きくして目を引く。")]
    [SerializeField] bool enableDrainPop = true;
    [Tooltip("消費が最大のときに加算されるスケール。0.12 で 12% 拡大。")]
    [SerializeField, Range(0f, 0.5f)] float drainPopScale = 0.12f;
    [Tooltip("拡大・復帰の追従速度。")]
    [SerializeField, Min(0f)] float drainPopLerpSpeed = 11f;

    PlayerLocomotionStamina stamina;
    Vector3 barRootBaseScale = Vector3.one;
    float lengthScale = -1f;
    float popScale;
    float overcharge;
    float lastOvercharge = -1f;
    Coroutine bindRoutine;
    float displayedRatio = -1f;
    float lastRawRatio = -1f;
    float flash;
    Color lastTone = new(-1f, -1f, -1f, -1f);
    bool gradientDirty = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void HandleAfterSceneLoad()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        RequestRefreshAll();
    }

    static void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => RequestRefreshAll();

    static void RequestRefreshAll()
    {
        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return;

        PlayerStaminaGaugeHud[] huds = canvasRoot.GetComponentsInChildren<PlayerStaminaGaugeHud>(true);
        for (int i = 0; i < huds.Length; i++)
        {
            if (huds[i] != null)
                huds[i].RebindPlayerStamina(forceRefresh: true);
        }
    }

    void Awake() => ResolveUiRefsIfMissing();

    void OnEnable()
    {
        ResolveUiRefsIfMissing();
        RebindPlayerStamina(forceRefresh: true);
    }

    void OnDisable()
    {
        if (bindRoutine != null)
        {
            StopCoroutine(bindRoutine);
            bindRoutine = null;
        }
    }

    void LateUpdate()
    {
        if (stamina == null)
        {
            RebindPlayerStamina(forceRefresh: true);
            return;
        }

        float target = Mathf.Clamp01(stamina.Normalized);

        TickDrainFlash(target);

        if (displayedRatio < 0f || smoothSpeed <= 0f)
            displayedRatio = target;
        else
            displayedRatio = Mathf.MoveTowards(
                displayedRatio, target, Mathf.Abs(target - displayedRatio) * smoothSpeed * Time.unscaledDeltaTime + 0.0005f);

        // 過充填の色は lengthScale から出すので、バーの変形を先に回す
        TickBarTransform();
        ApplyGaugeVisual(displayedRatio);
    }

    /// <summary>
    /// バーの横スケール（最大スタミナ由来）と、消費中の一時拡大をまとめて適用する。
    ///
    /// バーの土台・ゲージ・枠線はすべて barRoot の子なので、まとめてスケールすれば
    /// 塗り・トラフ・枠線がズレることはない。barRoot の pivot はバー左端に合わせてあり、
    /// 伸ばしてもポートレート側の付け根は動かない。
    /// </summary>
    void TickBarTransform()
    {
        if (barRoot == null)
            return;

        float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);

        float lengthTarget = scaleBarLengthWithMaxStamina ? ResolveLengthScale() : 1f;
        if (lengthScale < 0f || lengthLerpSpeed <= 0f)
            lengthScale = lengthTarget;
        else
            lengthScale = Mathf.MoveTowards(
                lengthScale,
                lengthTarget,
                Mathf.Abs(lengthTarget - lengthScale) * lengthLerpSpeed * dt + 0.0002f);

        float popTarget = enableDrainPop ? flash * drainPopScale : 0f;
        if (drainPopLerpSpeed <= 0f)
            popScale = popTarget;
        else
            popScale = Mathf.MoveTowards(
                popScale,
                popTarget,
                Mathf.Abs(popTarget - popScale) * drainPopLerpSpeed * dt + 0.0002f);

        float pop = 1f + popScale;
        Vector3 next = new(
            barRootBaseScale.x * lengthScale * pop,
            barRootBaseScale.y * pop,
            barRootBaseScale.z);

        if ((barRoot.localScale - next).sqrMagnitude > 0.0000001f)
            barRoot.localScale = next;

        overcharge = !enableOverchargeTint
            ? 0f
            : Mathf.Clamp01((lengthScale - hpBarLengthScale) / Mathf.Max(0.05f, overchargeSpan));

        if (!Mathf.Approximately(overcharge, lastOvercharge))
        {
            lastOvercharge = overcharge;
            gradientDirty = true;
        }
    }

    /// <summary>
    /// 最大スタミナを対数カーブでバー長倍率へ写す。
    ///
    /// ギルド強化の購入回数には上限が無い（maxStaminaPurchaseLimit = 0）。
    /// 線形＋クランプでも漸近線でも、どこかで「上げても見た目が変わらない」壁ができる。
    /// 対数には上限が無いので、<b>何万まで積んでも必ず伸び続ける</b>。
    /// 極端に強化した人ほどバーが長くなり、その異常さがそのまま画面に出る。
    ///
    /// 伸び幅は一定ではなく「掛け算で増やしたぶんだけ伸びる」。
    /// +150 で 0.35 倍ぶん伸び、次の 0.35 倍を得るにはさらに 2 倍積む必要がある。
    /// hardMaxLengthScale は画面外へ出さないためだけの安全弁で、通常は到達しない。
    /// </summary>
    float ResolveLengthScale()
    {
        if (stamina == null)
            return minLengthScale;

        float excess = stamina.MaxStamina - referenceMaxStamina;
        if (excess <= 0f)
            return minLengthScale;

        float grown = minLengthScale
            + lengthGrowthRate * Mathf.Log(1f + excess / Mathf.Max(1f, lengthGrowthSoftness));

        return Mathf.Min(grown, hardMaxLengthScale);
    }

    /// <summary>
    /// 減った量に比例して発光を立ち上げ、時間で戻す。
    /// 回避のような一撃の消費は強く、ダッシュのような持続消費は弱く光り続ける。
    /// </summary>
    void TickDrainFlash(float rawRatio)
    {
        if (!enableDrainFlash)
        {
            flash = 0f;
            lastRawRatio = rawRatio;
            return;
        }

        float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);

        if (lastRawRatio < 0f)
        {
            lastRawRatio = rawRatio;
            return;
        }

        float drop = lastRawRatio - rawRatio;
        lastRawRatio = rawRatio;

        float decayed = Mathf.Max(0f, flash - dt / flashFadeSeconds);

        if (drop > 0.00001f)
        {
            float burst = Mathf.Clamp01(drop * flashGain);
            // 減り続けている間は下限を保って、じわっと光ったままにする
            decayed = Mathf.Max(decayed, Mathf.Max(burst, sustainedDrainFlash));
        }

        float next = Mathf.Clamp01(decayed);
        if (!Mathf.Approximately(next, flash))
            gradientDirty = true;
        flash = next;
    }

    public void RebindPlayerStamina(bool forceRefresh = false)
    {
        ResolveUiRefsIfMissing();

        PlayerLocomotionStamina found = PlayerLocomotionStamina.FindPlayerInstance();
        if (!forceRefresh && found == stamina && stamina != null)
            return;

        if (found == null)
        {
            // 非アクティブ GO では StartCoroutine 不可（PlayerPanel 初期非表示など）
            if (!isActiveAndEnabled || !gameObject.activeInHierarchy)
                return;

            if (bindRoutine == null)
                bindRoutine = StartCoroutine(BindWhenStaminaReady());
            return;
        }

        if (bindRoutine != null)
        {
            StopCoroutine(bindRoutine);
            bindRoutine = null;
        }

        stamina = found;
        displayedRatio = -1f;
        lastRawRatio = -1f;
        flash = 0f;
        gradientDirty = true;
        lastTone = new Color(-1f, -1f, -1f, -1f);

        // -1 にしておくと次フレームでアニメせず即座に正しい長さへ吸い付く
        lengthScale = -1f;
        popScale = 0f;
        overcharge = 0f;
        lastOvercharge = -1f;
    }

    IEnumerator BindWhenStaminaReady()
    {
        ResolveUiRefsIfMissing();

        float deadline = Time.unscaledTime + BindTimeoutSeconds;
        while (stamina == null && Time.unscaledTime < deadline)
        {
            stamina = PlayerLocomotionStamina.FindPlayerInstance();
            if (stamina != null)
                break;
            yield return null;
        }

        bindRoutine = null;
        RebindPlayerStamina(forceRefresh: true);
    }

    void ApplyGaugeVisual(float ratio)
    {
        if (gaugeImage == null)
            return;

        Color tone = ResolveToneColor(ratio);
        if (!ColorsApproximatelyEqual(tone, lastTone))
        {
            lastTone = tone;
            gradientDirty = true;
        }

        if (gradientDirty)
        {
            UiTheme.GaugeEndpoints(tone, out Color left, out Color right);

            // 過充填ぶんは先端側を強く焼く。根元は青のまま残して、
            // 「どこから先が異常な長さなのか」が一目で分かるようにする。
            float over = overcharge * overchargeMax;
            if (over > 0.001f)
            {
                left = Color.Lerp(left, overchargeColor, over * 0.35f);
                right = Color.Lerp(right, overchargeColor, over);
            }

            float k = flash * flashMax;
            if (k > 0.001f)
            {
                left = Color.Lerp(left, flashColor, k);
                right = Color.Lerp(right, flashColor, k);
            }

            gaugeImage.SetGradientEndpoints(left, right);
            gradientDirty = false;
        }

        gaugeImage.SetRatio(ratio);
    }

    Color ResolveToneColor(float ratio)
    {
        if (ratio >= lowThreshold)
            return fullColor;

        float t = lowThreshold <= 0.0001f ? 1f : Mathf.Clamp01(ratio / lowThreshold);
        return Color.Lerp(lowColor, fullColor, t);
    }

    static bool ColorsApproximatelyEqual(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.002f
        && Mathf.Abs(a.g - b.g) < 0.002f
        && Mathf.Abs(a.b - b.b) < 0.002f;

    void ResolveUiRefsIfMissing()
    {
        if (gaugeImage == null && !string.IsNullOrEmpty(gaugeObjectName))
        {
            Transform found = FindChildByName(transform, gaugeObjectName);
            if (found != null)
                gaugeImage = found.GetComponent<ShapedGradientGaugeImage>();
        }

        if (barRoot == null && !string.IsNullOrEmpty(barRootObjectName))
        {
            Transform found = FindChildByName(transform, barRootObjectName);
            if (found != null)
                barRoot = found as RectTransform;
        }

        if (barRoot != null && lengthScale < 0f)
            barRootBaseScale = Vector3.one;
    }

    static Transform FindChildByName(Transform root, string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child.name == objectName)
                return child;

            Transform nested = FindChildByName(child, objectName);
            if (nested != null)
                return nested;
        }

        return null;
    }
}
