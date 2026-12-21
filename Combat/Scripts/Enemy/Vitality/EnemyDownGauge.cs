using UnityEngine;
using DungeonGen;

/// <summary>
/// プレイヤー近接ヒットでたまる「ダウンゲージ」。満タンで <see cref="EnemyDownStateController"/> が倒れモーションへ。
/// 加算量は武器・素手のダウンポイント（ダメージ量とは無関係）。
/// <see cref="Health"/> と同じ GameObject に置く（ヒット解決は health.GetComponent のみ）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Health))]
public class EnemyDownGauge : MonoBehaviour
{
    [Header("ゲージ")]
    [SerializeField, Min(1f)] float maxGauge = 100f;
    [Tooltip("最後のヒットからこの秒数経過後に減衰開始。")]
    [SerializeField, Min(0f)] float decayDelayAfterHit = 3f;
    [SerializeField, Min(0f)] float decayPerSecond = 5f;
    [Tooltip("ダウン解除後に残すゲージ割合（0=空、1=満タン近く残す）。")]
    [SerializeField, Range(0f, 1f)] float gaugeRetainRatioAfterDown = 0f;

    [Header("連続ダウン防止")]
    [Tooltip("起き上がったあと、この秒数はゲージが溜まらない。ダウン→起き上がり→すぐダウン、の無限ハメを防ぐ。")]
    [SerializeField, Min(0f)] float postDownImmunitySeconds = 3f;

    [Header("ダウンした瞬間の演出")]
    [SerializeField, Range(0f, 1f)] float breakFlashStrength = 1f;
    [SerializeField, Min(0.05f)] float breakFlashSeconds = 0.35f;
    [Header("ダウンした瞬間の音（エルデンリングのスタンス崩し風: 割れる音 + 重い衝撃 + 低い土台）")]
    [Tooltip("高音の「パキッ」と割れる音（ガラス）。空なら鳴らさない。")]
    [SerializeField] AudioClip[] breakCrackClips;
    [SerializeField, Range(0f, 1.5f)] float breakCrackVolume = 0.85f;
    [SerializeField, Range(0.5f, 1.5f)] float breakCrackPitch = 0.95f;
    [Tooltip("中域の重い衝撃（金属の重い一撃）。空なら鳴らさない。")]
    [SerializeField] AudioClip[] breakBodyClips;
    [SerializeField, Range(0f, 1.5f)] float breakBodyVolume = 1f;
    [SerializeField, Range(0.5f, 1.5f)] float breakBodyPitch = 0.8f;
    [Tooltip("低い土台の音（ドンと腹に来る低音）。ピッチを下げて鳴らす。空なら鳴らさない。")]
    [SerializeField] AudioClip[] breakSfxClips;
    [SerializeField, Range(0f, 1.5f)] float breakSfxVolume = 0.9f;
    [SerializeField, Range(0.5f, 1.5f)] float breakSfxPitch = 0.92f;

    [Header("雑魚ワンパン")]
    [Tooltip("ON: 一度ダウンした雑魚（カテゴリA / weight<=1）は次の近接ヒットで即死。")]
    [SerializeField] bool enableWonderKillForMinions = true;

    [Header("連携")]
    [SerializeField] EnemyDownStateController downState;
    [SerializeField] Health health;
    [Tooltip("OFF ならゲージは溜まるがダウンは発生しない（UI プレビュー用）。")]
    [SerializeField] bool allowDownBreak = true;

    float currentGauge;
    float lastHitUnscaledTime = -999f;
    bool hasBeenDownedOnce;
    float immuneUntilUnscaled = -999f;

    public float MaxGauge => maxGauge;
    public float CurrentGauge => currentGauge;
    public float FillRatio => maxGauge > 0f ? Mathf.Clamp01(currentGauge / maxGauge) : 0f;
    public bool IsGaugeFull => currentGauge >= maxGauge - 0.001f;
    public bool HasBeenDownedOnce => hasBeenDownedOnce;

    public event System.Action<float> GaugeChanged;
    public event System.Action DownBreakTriggered;

    void Awake()
    {
        if (health == null)
            health = GetComponent<Health>();
        if (downState == null)
            downState = GetComponent<EnemyDownStateController>();

        // 生成時は必ず空。UI 側が Slider の初期見た目（満タン）を残さないよう通知する。
        currentGauge = 0f;
        hasBeenDownedOnce = false;
        lastHitUnscaledTime = -999f;
    }

    void OnEnable()
    {
        GaugeChanged?.Invoke(FillRatio);
    }

    void Update()
    {
        if (currentGauge <= 0f)
            return;
        if (downState != null && downState.IsDowned)
            return;
        if (health != null && health.IsDead)
            return;

        if (Time.unscaledTime - lastHitUnscaledTime < decayDelayAfterHit)
            return;

        float decay = decayPerSecond * Time.deltaTime;
        if (decay <= 0f)
            return;

        SetGauge(currentGauge - decay, invokeEvent: true);
    }

    /// <summary>
    /// プレイヤー近接ヒット後。武器・素手のダウンポイント分だけゲージを加算する。
    /// </summary>
    /// <returns>ダウン演出を開始したら true。</returns>
    /// <summary>
    /// ダウン値の倍率を外から決める口（2026-10-19）。静寂の番人は「隙に当てると何倍も溜まる」体幹にするのに使う。
    /// null なら等倍。
    /// </summary>
    public System.Func<float, float> DownPointsModifier;

    /// <summary>溜まり方・減り方を外から変える（番人の体幹）。</summary>
    public void ConfigureGauge(float max, float decayDelay, float decayRate, float postDownImmunity)
    {
        maxGauge = Mathf.Max(1f, max);
        decayDelayAfterHit = Mathf.Max(0f, decayDelay);
        decayPerSecond = Mathf.Max(0f, decayRate);
        postDownImmunitySeconds = Mathf.Max(0f, postDownImmunity);
    }

    public bool TryApplyPlayerMeleeHit(float downPoints)
    {
        if (DownPointsModifier != null)
            downPoints = DownPointsModifier(downPoints);
        if (!isActiveAndEnabled)
            return false;

        if (health != null && health.IsDead)
            return false;

        if (downState != null && downState.IsDowned)
            return false;

        if (enableWonderKillForMinions && hasBeenDownedOnce && TryWonderKillMinion())
            return true;

        if (downPoints <= 0f)
            return false;

        lastHitUnscaledTime = Time.unscaledTime;

        // 起き上がった直後はゲージが溜まらない（連続ダウン防止）
        if (Time.unscaledTime < immuneUntilUnscaled)
            return false;

        if (IsGaugeFull)
            return TryTriggerDownBreak();

        SetGauge(currentGauge + downPoints, invokeEvent: true);

        if (IsGaugeFull)
            return TryTriggerDownBreak();

        return false;
    }

    bool TryTriggerDownBreak()
    {
        if (!allowDownBreak)
            return false;

        if (downState == null || !downState.CanPlayDownAnimation)
            return false;

        SetGauge(0f, invokeEvent: true);

        DownBreakTriggered?.Invoke();
        hasBeenDownedOnce = true;
        downState.BeginDown();
        PlayBreakFeedback();
        return true;
    }

    bool TryWonderKillMinion()
    {
        if (health == null || health.IsDead || !IsMinionEnemy())
            return false;

        health.TakeDamageIgnoringDefense(health.CurrentHealth);
        return true;
    }

    bool IsMinionEnemy()
    {
        EnemyDangerMetadata metadata = GetComponent<EnemyDangerMetadata>();
        if (metadata != null && metadata.Category == EnemyDangerCategory.A)
            return true;

        EnemyCombatVitality vitality = health as EnemyCombatVitality
            ?? GetComponent<EnemyCombatVitality>();
        return vitality != null && vitality.Weight <= 1;
    }

    void PlayBreakFeedback()
    {
        EnemyHitFlash flash = GetComponent<EnemyHitFlash>();
        if (flash != null && breakFlashStrength > 0f)
            flash.Flash(breakFlashStrength, breakFlashSeconds);

        // 3層を同時に鳴らす。どれも尾を切って重ねても濁らないようにする（2D = 距離で小さくならない）
        Vector3 pos = transform.position;
        PlayBreakLayer(breakCrackClips, breakCrackVolume, breakCrackPitch, pos, 0.55f);
        PlayBreakLayer(breakBodyClips, breakBodyVolume, breakBodyPitch, pos, 0.6f);
        PlayBreakLayer(breakSfxClips, breakSfxVolume, breakSfxPitch, pos, 0.7f);
    }

    static void PlayBreakLayer(AudioClip[] clips, float volume, float pitch, Vector3 pos, float trimSeconds)
    {
        if (clips == null || clips.Length == 0)
            return;

        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null)
            return;

        float p = pitch * Random.Range(0.96f, 1.04f);
        CombatOneShotAudio.PlayTrimmed(clip, pos, volume, p, GameSfxBus.Sfx, 0f, trimSeconds);
    }

    public void OnDownStateEnded()
    {
        immuneUntilUnscaled = Time.unscaledTime + postDownImmunitySeconds;
        SetGauge(maxGauge * Mathf.Clamp01(gaugeRetainRatioAfterDown), invokeEvent: true);
        lastHitUnscaledTime = Time.unscaledTime;
    }

    public void ResetGauge()
    {
        SetGauge(0f, invokeEvent: true);
        lastHitUnscaledTime = -999f;
    }

    void SetGauge(float value, bool invokeEvent)
    {
        float prev = currentGauge;
        currentGauge = Mathf.Clamp(value, 0f, maxGauge);
        if (invokeEvent && !Mathf.Approximately(prev, currentGauge))
            GaugeChanged?.Invoke(FillRatio);
    }

    void OnDisable()
    {
        if (downState != null && downState.IsDowned)
            downState.CancelDownImmediately();
    }
}
