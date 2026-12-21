using System;
using UnityEngine;

/// <summary>
/// HP ゲージが完全な赤になったタイミングから心音を鳴らす。
///
/// 設計上の要点:
/// - 発動閾値は <see cref="PlayerHpGaugeHud"/> の lowHpThreshold を参照する。
///   数値をこちらに持つと、HUD 側を調整したときに「赤」と鼓動がズレるため。
/// - 判定に使うのは <see cref="Health.DisplayedHealthRatio01"/>（ゲージの表示値）。
///   実 HP を見るとゲージが赤へ向かう途中で先に鳴り出してしまう。
/// - 音はループクリップなのでテンポの真実はクリップ側にある。
///   よって拍イベントは AudioSource の再生位置から逆算し、映像側をそこへ同期させる。
/// </summary>
[DisallowMultipleComponent]
public class PlayerLowHpHeartbeat : MonoBehaviour
{
    /// <summary>演出の間、低体力の心音と赤い縁取りを止める（2026-10-17 取得演出）。</summary>
    public static bool SuppressForCinematic;

    const float PauseTimeScaleEpsilon = 0.0001f;

    [SerializeField] PlayerLowHpHeartbeatProfile profile;
    [SerializeField] Health health;
    [Tooltip("プロファイルにクリップが無い場合のフォールバック。")]
    [SerializeField] AudioClip loopClipOverride;

    /// <summary>拍が発火したときに呼ばれる。引数は (強さ 0-1, 主拍かどうか)。</summary>
    public event Action<float, bool> Beat;

    /// <summary>0 = 閾値ちょうど、1 = ほぼ死。演出強度はすべてこの値で駆動する。</summary>
    public float Danger01 => danger01;

    /// <summary>鼓動が鳴っている（またはフェード中）か。</summary>
    public bool IsEngaged => engaged;

    /// <summary>
    /// 演出の立ち上がり具合（0 = 完全に消灯、1 = 全開）。
    /// 音量と映像の濃度を同じ値で掛けることで、フェードイン/アウトが必ず一致する。
    /// </summary>
    public float Presence01 => presence01;

    /// <summary>各演出チャンネルが共有するプロファイル。</summary>
    public PlayerLowHpHeartbeatProfile Profile => ResolveProfile();

    PlayerLowHpHeartbeatProfile runtimeProfile;
    AudioSource source;
    GameObject audioHost;

    bool engaged;
    float danger01;
    float dangerVelocity;
    float presence01;
    float lastPlaybackTime = -1f;
    bool warnedMissingClip;

    // ---- 2026-10-21: ずっと鳴りっぱなしをやめる ----
    // HP が赤でも、鳴らすのは「危ない時」だけ。戦闘が終わったら静かに消える。
    // ・1層の起き上がり〜渦を取るまでは鳴らし続ける（ピンチの演出）
    // ・殴られた／戦闘の手が動いた／敵が見えている → 鳴らす（holdSeconds 秒保持）
    // ・HP が criticalRatio 以下 → 敵がいなくても鳴らす
    const float AlertHoldSeconds = 3.5f;
    const float AlertAttackSeconds = 0.25f;
    const float AlertReleaseSeconds = 2.5f;
    const float CriticalRatio = 0.10f;
    const float EnemyPollInterval = 0.4f;
    const float EnemySeeRadius = 10f;

    float attention01;
    float alertHoldUntil = -999f;
    float nextEnemyPoll;
    bool enemyVisible;

    // 死んで起き上がった直後の HP 25%（妖精を吸うまで）は、最初の起き上がりと同じく鳴らし続ける
    static bool s_respawnPinch;
    static bool s_respawnPinchSeen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_respawnPinch = false;
        s_respawnPinchSeen = false;
    }

    /// <summary>死亡後の起き上がりで呼ぶ。HP が赤から抜けるまで心音を鳴らし続ける。</summary>
    public static void BeginRespawnPinch()
    {
        s_respawnPinch = true;
        s_respawnPinchSeen = false;
    }

    /// <summary>今どれだけ「危ない」として鳴らしているか（0 = 静か, 1 = 全開）。</summary>
    public float Attention01 => attention01;

    void Awake()
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
    }

    void OnEnable()
    {
        engaged = false;
        danger01 = 0f;
        dangerVelocity = 0f;
        presence01 = 0f;
        lastPlaybackTime = -1f;
        attention01 = 0f;
        alertHoldUntil = -999f;
        enemyVisible = false;
    }

    void OnDisable() => StopAudioImmediate();

    void OnDestroy()
    {
        if (audioHost != null)
            Destroy(audioHost);
    }

    void Update()
    {
        if (health == null)
        {
            health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);
            if (health == null)
                return;
        }

        PlayerLowHpHeartbeatProfile p = ResolveProfile();

        // ポーズ中は位相ごと凍結する。ピッチ 0 で AudioSource も停止状態になる。
        // 演出が止めさせている間は、世界の時間が止まっていても実時間で引かせる（2026-10-17 取得演出）
        if (Time.timeScale <= PauseTimeScaleEpsilon && !SuppressForCinematic)
        {
            if (source != null)
                source.pitch = 0f;
            return;
        }

        float dt = Time.unscaledDeltaTime;
        float ratio = SuppressForCinematic ? 1f : Mathf.Clamp01(health.DisplayedHealthRatio01);
        float threshold = ResolveLowHpThreshold(p);

        UpdateEngagement(p, ratio, threshold);
        UpdateDanger(p, dt, ratio, threshold);
        UpdateAttention(dt, ratio);
        UpdateAudio(p, dt);
        UpdateBeats(p);
    }

    // ---------------------------------------------------------------- 発動判定

    void UpdateEngagement(PlayerLowHpHeartbeatProfile p, float ratio, float threshold)
    {
        if (health.IsDead)
        {
            engaged = false;
            return;
        }

        if (!engaged)
        {
            // 突入は閾値ぴったり。ゲージが赤へ切り替わるのと同じフレームで鳴り始める。
            if (ratio <= threshold)
                engaged = true;
            return;
        }

        // 離脱側だけヒステリシスを入れて、境界での点滅を防ぐ。
        if (ratio >= threshold + p.ExitMargin)
            engaged = false;
    }

    void UpdateDanger(PlayerLowHpHeartbeatProfile p, float dt, float ratio, float threshold)
    {
        float target = 0f;
        if (engaged)
        {
            float raw = Mathf.InverseLerp(threshold, p.FullDangerRatio, ratio);
            target = Mathf.Pow(Mathf.Clamp01(raw), p.DangerCurveExponent);
        }

        danger01 = Mathf.SmoothDamp(danger01, target, ref dangerVelocity, p.DangerSmoothTime, Mathf.Infinity, dt);
        danger01 = Mathf.Clamp01(danger01);
    }

    // ---------------------------------------------------------------- 危ない時だけ鳴らす

    void UpdateAttention(float dt, float ratio)
    {
        float now = Time.unscaledTime;
        if (!engaged)
        {
            attention01 = 0f;
            alertHoldUntil = -999f;
            enemyVisible = false;
            // 回復して赤を抜けたら、死亡後のピンチは終わり
            if (s_respawnPinch && s_respawnPinchSeen)
                s_respawnPinch = false;
            return;
        }

        bool alert = false;

        if (s_respawnPinch)
        {
            s_respawnPinchSeen = true;
            alert = true;
        }

        // 1層で渦を取る前（起き上がりの HP 25%）はピンチの演出として鳴らし続ける
        if (RunGoal.Depth == 0 && !DrainHoleGrantState.IsGranted)
            alert = true;

        if (ratio <= CriticalRatio)
            alert = true;

        // 被弾・攻撃・吸収・近くでのダメージ・回避など（ガイドと同じ「戦闘の手」）
        if (GameplayGuideCombatCalm.SecondsSinceActivity < 0.5f)
            alert = true;
        if (health != null && Time.time - health.LastDamageTime < 0.5f)
            alert = true;

        if (now >= nextEnemyPoll)
        {
            nextEnemyPoll = now + EnemyPollInterval;
            enemyVisible = GameplayGuideSightUtility.TryFindVisibleEnemy(transform, EnemySeeRadius, 4f, null, out _);
        }
        if (enemyVisible)
            alert = true;

        if (alert)
            alertHoldUntil = now + AlertHoldSeconds;

        float target = now < alertHoldUntil ? 1f : 0f;
        float seconds = target > attention01 ? AlertAttackSeconds : AlertReleaseSeconds;
        attention01 = Mathf.MoveTowards(attention01, target, dt / seconds);
    }

    // ---------------------------------------------------------------- オーディオ

    void UpdateAudio(PlayerLowHpHeartbeatProfile p, float dt)
    {
        AudioClip clip = ResolveClip(p);
        if (clip == null)
        {
            if (!warnedMissingClip)
            {
                warnedMissingClip = true;
                Debug.LogWarning($"[{nameof(PlayerLowHpHeartbeat)}] 心音クリップが未設定のため鳴らせません。", this);
            }
            return;
        }

        // 立ち上がりは danger01 と切り離して 0-1 で管理する。
        // 混ぜてしまうと、HP が動いた瞬間にフェード速度まで変わって挙動が読めなくなる。
        float fadeSeconds = engaged
            ? p.FadeInSeconds
            : (health.IsDead ? p.DeathFadeSeconds : p.FadeOutSeconds);

        presence01 = Mathf.MoveTowards(
            presence01,
            engaged ? 1f : 0f,
            dt / Mathf.Max(0.01f, fadeSeconds));

        if (presence01 <= 0.0001f && !engaged)
        {
            StopAudioImmediate();
            return;
        }

        EnsureAudioSource(clip);
        if (source == null)
            return;

        if (!source.isPlaying)
        {
            source.clip = clip;
            source.time = 0f;
            lastPlaybackTime = -1f;
            source.Play();
        }

        source.volume = Mathf.Lerp(p.VolumeMin, p.VolumeMax, danger01) * presence01 * attention01;

        float pitch = Mathf.Lerp(p.PitchMin, p.PitchMax, danger01);
        // ワールドスロー中は鼓動も引き伸ばす。Unity の AudioSource は timeScale の影響を受けないため明示的に掛ける。
        float slowFactor = Mathf.Lerp(1f, Mathf.Clamp01(Time.timeScale), p.SlowdownInfluence01);
        source.pitch = pitch * slowFactor;
    }

    void EnsureAudioSource(AudioClip clip)
    {
        if (source != null)
            return;

        audioHost = new GameObject("LowHpHeartbeatAudio");
        audioHost.transform.SetParent(transform, false);

        source = audioHost.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(source);
        source.clip = clip;
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;   // 頭の中で鳴っている感を出すため完全な 2D
        source.volume = 0f;
        source.priority = 32;
    }

    void StopAudioImmediate()
    {
        presence01 = 0f;
        lastPlaybackTime = -1f;
        if (source == null)
            return;

        source.Stop();
        source.volume = 0f;
    }

    // ---------------------------------------------------------------- 拍イベント

    void UpdateBeats(PlayerLowHpHeartbeatProfile p)
    {
        if (source == null || !source.isPlaying || source.clip == null)
        {
            lastPlaybackTime = -1f;
            return;
        }

        float clipLength = source.clip.length;
        float now = source.time;

        if (lastPlaybackTime < 0f)
        {
            lastPlaybackTime = now;
            return;
        }

        if (now < lastPlaybackTime)
        {
            // ループで折り返した
            FireOnsetsInRange(p, lastPlaybackTime, clipLength);
            FireOnsetsInRange(p, -1f, now);
        }
        else
        {
            FireOnsetsInRange(p, lastPlaybackTime, now);
        }

        lastPlaybackTime = now;
    }

    /// <summary>(from, to] の区間に入った拍を発火する。</summary>
    void FireOnsetsInRange(PlayerLowHpHeartbeatProfile p, float from, float to)
    {
        if (to <= from)
            return;

        float lead = p.BeatLeadSeconds;
        EmitFromTable(p.PrimaryOnsetSeconds, lead, from, to, 1f, true, p);
        EmitFromTable(p.SecondaryOnsetSeconds, lead, from, to, p.SecondaryStrength, false, p);
    }

    void EmitFromTable(
        float[] onsets,
        float lead,
        float from,
        float to,
        float strength,
        bool isPrimary,
        PlayerLowHpHeartbeatProfile p)
    {
        if (onsets == null)
            return;

        for (int i = 0; i < onsets.Length; i++)
        {
            float at = onsets[i] - lead;
            if (at <= from || at > to)
                continue;

            if (p.LogBeats)
                Debug.Log($"[Heartbeat] beat primary={isPrimary} danger={danger01:F2} t={at:F3}", this);

            // 静かにしている間は赤い縁の脈もほぼ止める（縁そのものは残す）
            Beat?.Invoke(strength * Mathf.Lerp(0.15f, 1f, attention01), isPrimary);
        }
    }

    // ---------------------------------------------------------------- 解決ヘルパ

    float ResolveLowHpThreshold(PlayerLowHpHeartbeatProfile p)
    {
        // HUD が真実。見つからないときだけプロファイルの値に落とす。
        if (PlayerHpGaugeHud.TryGetLowHpThreshold(out float hudThreshold))
            return hudThreshold;

        return p.FallbackLowHpThreshold;
    }

    AudioClip ResolveClip(PlayerLowHpHeartbeatProfile p) =>
        p.LoopClip != null ? p.LoopClip : loopClipOverride;

    PlayerLowHpHeartbeatProfile ResolveProfile()
    {
        if (profile != null)
            return profile;

        if (runtimeProfile == null)
            runtimeProfile = ScriptableObject.CreateInstance<PlayerLowHpHeartbeatProfile>();

        return runtimeProfile;
    }
}
