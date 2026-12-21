using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// プレイヤー HP を Main Canvas の PlayerPanel 上 HpSlider に表示する。
/// </summary>
[DisallowMultipleComponent]
public class PlayerHpGaugeHud : MonoBehaviour
{
    const float BindTimeoutSeconds = 12f;

    [Header("UI（Inspector でドラッグ推奨）")]
    [SerializeField] Slider hpSlider;
    [SerializeField] ShapedGradientGaugeImage gaugeImage;

    [Header("未割当時の検索名")]
    [SerializeField] string hpSliderObjectName = "HpSlider";

    // 色は UiTheme（真鍮と墨）から取る。HP は常に赤系で、瀕死だけ一段明るくする。
    // かつての緑→黄→赤は、真鍮の画面の中で HP だけ別のゲームに見えていた。
    static Color hpHighColor => UiTheme.Hp;
    static Color hpMidColor => UiTheme.Hp;
    static Color hpLowColor => UiTheme.HpCritical;

    [Header("閾値")]
    [SerializeField, Range(0.05f, 0.95f)] float midHpThreshold = 0.55f;
    [SerializeField, Range(0.05f, 0.5f)] float lowHpThreshold = 0.25f;

    [Header("被弾時の発光")]
    [SerializeField] bool enableDamageFlash = true;
    static Color damageFlashColor => UiTheme.DamageFlash;
    [Tooltip("発光が消えるまでの時間（秒）。")]
    [SerializeField, Min(0.02f)] float flashFadeSeconds = 0.28f;
    [Tooltip("発光の最大の強さ。1 で完全に damageFlashColor。")]
    [SerializeField, Range(0f, 1f)] float flashMax = 0.9f;

    // 自然回復で毎フレーム光らせたくないので、被弾のように HP の増減では拾わない。
    // 回復アイテム側から FlashHealOnPlayer() を呼んでもらう。
    static Color healFlashColor => UiTheme.Heal;
    [Header("回復時の発光")]
    [Tooltip("回復の発光が消えるまでの時間（秒）。被弾より少し長く残すと「増えた」が読みやすい。")]
    [SerializeField, Min(0.02f)] float healFlashFadeSeconds = 0.45f;

    Health health;
    Coroutine bindRoutine;
    float lastRatio = -1f;
    Color lastTone = new(-1f, -1f, -1f, -1f);
    float lastRawHealth = -1f;
    float flash;

    // 発光中の色と減衰時間。被弾と回復で使い回す（同時に光ることは無い）。
    Color flashTint;
    float flashFadeCurrentSeconds;

    static PlayerHpGaugeHud s_thresholdSource;

    /// <summary>ゲージが完全な赤 <see cref="hpLowColor"/> になる HP 割合。</summary>
    public float LowHpThreshold => lowHpThreshold;

    /// <summary>
    /// 実際に描いているゲージ本体。削れ跡バー（<see cref="PlayerHpChipResidueBar"/>）が
    /// 「どの Image の後ろに、どんな形で敷けばいいか」を知るための参照口。
    /// 同じ探索ロジックを 2 箇所に書くと、片方だけ Canvas の構成変更に取り残される。
    /// </summary>
    public ShapedGradientGaugeImage GaugeImage
    {
        get
        {
            if (gaugeImage == null)
                ResolveUiRefsIfMissing();
            return gaugeImage;
        }
    }

    /// <summary>今バインドしているプレイヤーの Health。まだ見つかっていなければ null。</summary>
    public Health BoundHealth => health;

    /// <summary>ゲージ色が完全な赤に到達しているか。表示値ベースなので見た目と一致する。</summary>
    public bool IsLowHpTone => health != null && health.DisplayedHealthRatio01 <= lowHpThreshold;

    /// <summary>
    /// 瀕死演出（<see cref="PlayerLowHpHeartbeat"/> など）が閾値を二重管理しないための参照口。
    /// HUD が非アクティブでも値を取れるよう、非アクティブ含めて検索する。
    /// </summary>
    public static bool TryGetLowHpThreshold(out float threshold)
    {
        if (s_thresholdSource == null)
            s_thresholdSource = FindThresholdSource();

        if (s_thresholdSource == null)
        {
            threshold = 0f;
            return false;
        }

        threshold = s_thresholdSource.lowHpThreshold;
        return true;
    }

    static PlayerHpGaugeHud FindThresholdSource()
    {
        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return null;

        PlayerHpGaugeHud[] huds = canvasRoot.GetComponentsInChildren<PlayerHpGaugeHud>(true);
        return huds.Length > 0 ? huds[0] : null;
    }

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
        s_thresholdSource = null;   // シーンをまたいだ破棄済み参照を持ち越さない

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return;

        PlayerHpGaugeHud[] huds = canvasRoot.GetComponentsInChildren<PlayerHpGaugeHud>(true);
        for (int i = 0; i < huds.Length; i++)
        {
            if (huds[i] != null)
                huds[i].RebindPlayerHealth(forceRefresh: true);
        }
    }

    void Awake() => ResolveUiRefsIfMissing();

    void OnEnable()
    {
        s_thresholdSource = this;
        ResolveUiRefsIfMissing();
        RebindPlayerHealth(forceRefresh: true);
    }

    void OnDisable()
    {
        UnsubscribeHealth();
        if (bindRoutine != null)
        {
            StopCoroutine(bindRoutine);
            bindRoutine = null;
        }
    }

    void LateUpdate()
    {
        if (!IsHealthBindingValid())
        {
            RebindPlayerHealth(forceRefresh: true);
            return;
        }

        TickDamageFlash();
        RefreshGaugeIfChanged();
    }

    /// <summary>
    /// 被弾した瞬間に発光を立ち上げ、時間で戻す。
    /// 表示値（DisplayedHealthRatio01）は遅れて追従するので、判定は実 HP の変化で行う。
    /// </summary>
    void TickDamageFlash()
    {
        float raw = health.CurrentHealth;

        if (lastRawHealth < 0f)
        {
            lastRawHealth = raw;
            return;
        }

        // 被弾の発光を切っていても、回復の発光は減衰させ続ける必要がある。
        // ここで return すると FlashHeal() の光が点きっぱなしになる。
        bool damaged = enableDamageFlash && raw < lastRawHealth - 0.0001f;
        lastRawHealth = raw;

        float before = flash;
        if (damaged)
        {
            flash = 1f;
            flashTint = damageFlashColor;
            flashFadeCurrentSeconds = flashFadeSeconds;
        }
        else
        {
            float fade = flashFadeCurrentSeconds > 0.0001f ? flashFadeCurrentSeconds : flashFadeSeconds;
            flash = Mathf.Max(0f, flash - Mathf.Max(0.0001f, Time.unscaledDeltaTime) / fade);
        }

        // 初回は下の RefreshGaugeIfChanged が描き直すので、ここでは触らない。
        if (lastRatio >= 0f && lastTone.r >= 0f && !Mathf.Approximately(before, flash))
            ApplyGaugeVisual(lastRatio, lastTone);
    }

    /// <summary>
    /// 回復した瞬間にゲージを回復色で光らせる。
    ///
    /// 被弾のように HP の増減から自動で拾わないのは、自然回復や最大 HP の再計算でも
    /// 値が増えるため。<b>飲んだ／拾ったという出来事</b>のときだけ呼んでほしい。
    /// </summary>
    public static void FlashHealOnPlayer()
    {
        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return;

        PlayerHpGaugeHud[] huds = canvasRoot.GetComponentsInChildren<PlayerHpGaugeHud>(true);
        for (int i = 0; i < huds.Length; i++)
            huds[i]?.FlashHeal();
    }

    /// <summary>このゲージだけを回復色で光らせる。</summary>
    public void FlashHeal()
    {
        flash = 1f;
        flashTint = healFlashColor;
        flashFadeCurrentSeconds = Mathf.Max(0.02f, healFlashFadeSeconds);

        // 次の LateUpdate を待たずに描き直す。「飲んだ瞬間」に光ってほしい。
        if (lastRatio >= 0f && lastTone.r >= 0f)
            ApplyGaugeVisual(lastRatio, lastTone);
    }

    public void RebindPlayerHealth(bool forceRefresh = false)
    {
        ResolveUiRefsIfMissing();

        Health found = FindPlayerHealth();
        if (!forceRefresh && found == health && IsHealthBindingValid())
            return;

        if (found == null)
        {
            // 非アクティブ GO では StartCoroutine 不可（PlayerPanel 初期非表示など）
            if (!isActiveAndEnabled || !gameObject.activeInHierarchy)
                return;

            if (bindRoutine == null)
                bindRoutine = StartCoroutine(BindWhenHealthReady());
            return;
        }

        if (bindRoutine != null)
        {
            StopCoroutine(bindRoutine);
            bindRoutine = null;
        }

        UnsubscribeHealth();
        health = found;
        lastRatio = -1f;
        lastRawHealth = -1f;
        flash = 0f;
        lastTone = new(-1f, -1f, -1f, -1f);
        SubscribeHealth();
        RefreshGaugeIfChanged(force: true);
    }

    bool IsHealthBindingValid() => health != null;

    void HandleHealthChanged() => RefreshGaugeIfChanged(force: true);

    void RefreshGaugeIfChanged(bool force = false)
    {
        if (health == null)
            return;

        float safeMax = Mathf.Max(1f, health.maxHealth);
        float ratio = Mathf.Clamp01(health.DisplayedHealthRatio01);
        Color tone = ResolveHpToneColor(ratio);
        if (!force
            && Mathf.Approximately(ratio, lastRatio)
            && ColorsApproximatelyEqual(tone, lastTone))
        {
            return;
        }

        ApplyGaugeVisual(ratio, tone);
    }

    IEnumerator BindWhenHealthReady()
    {
        ResolveUiRefsIfMissing();

        float deadline = Time.unscaledTime + BindTimeoutSeconds;
        while (health == null && Time.unscaledTime < deadline)
        {
            health = FindPlayerHealth();
            if (health != null)
                break;
            yield return null;
        }

        bindRoutine = null;
        RebindPlayerHealth(forceRefresh: true);
    }

    void SubscribeHealth()
    {
        if (health == null)
            return;

        health.HealthChanged -= HandleHealthChanged;
        health.HealthChanged += HandleHealthChanged;
    }

    void UnsubscribeHealth()
    {
        if (health == null)
            return;

        health.HealthChanged -= HandleHealthChanged;
    }

    void ApplyGaugeVisual(float ratio, Color tone)
    {
        if (gaugeImage == null)
            ResolveUiRefsIfMissing();
        if (gaugeImage == null)
            return;

        ratio = Mathf.Clamp01(ratio);
        tone.a = 1f;
        lastRatio = ratio;
        lastTone = tone;

        if (hpSlider != null)
        {
            hpSlider.minValue = 0f;
            hpSlider.maxValue = 1f;
            hpSlider.value = ratio;
        }

        UiTheme.GaugeEndpoints(tone, out Color left, out Color right);
        float k = flash * flashMax;
        if (k > 0.001f)
        {
            Color tint = flashTint.a > 0f ? flashTint : damageFlashColor;
            left = Color.Lerp(left, tint, k);
            right = Color.Lerp(right, tint, k);
        }

        gaugeImage.SetGradientEndpoints(left, right);
        gaugeImage.SetRatio(ratio);
    }

    Color ResolveHpToneColor(float ratio)
    {
        if (ratio <= lowHpThreshold)
            return hpLowColor;

        if (ratio <= midHpThreshold)
        {
            float t = Mathf.InverseLerp(lowHpThreshold, midHpThreshold, ratio);
            return Color.Lerp(hpLowColor, hpMidColor, t);
        }

        float highT = Mathf.InverseLerp(midHpThreshold, 1f, ratio);
        return Color.Lerp(hpMidColor, hpHighColor, highT);
    }

    static bool ColorsApproximatelyEqual(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.04f
        && Mathf.Abs(a.g - b.g) < 0.04f
        && Mathf.Abs(a.b - b.b) < 0.04f;

    static Health FindPlayerHealth()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return null;

        Health found = player.GetComponent<Health>();
        return found != null ? found : player.GetComponentInChildren<Health>(true);
    }

    void ResolveUiRefsIfMissing()
    {
        if (hpSlider == null && !string.IsNullOrEmpty(hpSliderObjectName))
        {
            Transform found = FindChildRecursive(transform, hpSliderObjectName);
            if (found != null)
                hpSlider = found.GetComponent<Slider>();
        }

        if (gaugeImage == null && hpSlider != null)
            gaugeImage = ShapedGradientGaugeImage.FindOnSlider(hpSlider.transform, "HpGauge", "HpMask");
    }

    static Transform FindChildRecursive(Transform root, string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;
        if (root.name == objectName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildRecursive(root.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }
}
