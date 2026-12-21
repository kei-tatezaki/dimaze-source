using System.Collections;
using UnityEngine;

/// <summary>
/// プレイヤーが敵の攻撃を「実際に食らった」瞬間の手応え。
///
/// これまでこのゲームは、被弾しても
///   ・画面ふちが赤くなる（PlayerDamageScreenEdgeFeedback）
///   ・吹っ飛ぶ（PlayerKnockbackController）
///   ・HP ゲージが1秒かけて減る
/// の3つしか起きていなかった。時間もカメラも一切反応していないので、
/// どれだけ吹っ飛んでも「痛い」と感じない。
///
/// ここで足すのは2つだけ。どちらも既存の仕組みを呼ぶだけで、新規アセットは要らない。
///   1. ヒットストップ  … 当たった瞬間に時間が止まる。吹っ飛びが「溜めてから爆発する」形になる
///   2. カメラの一撃    … 殴られた向きへカメラを突き飛ばす。どこから食らったかが画面で分かる
///
/// <b>どこでダメージを拾うか（2026-09-19 に付け替え）。</b>
/// 以前は近接ヒットボックス（MeleeDamageHitbox.EnemyHitPlayer）と
/// 遠距離弾（EnemyRangedProjectile）の 2 経路だけを見ていた。
/// この 2 つを通らない攻撃 ―― キノコの圧し潰し・古樹の根・環境ダメージ・
/// 体の部位（BodyPart）へのヒット ―― では時間もカメラも反応しないので、
/// 「攻撃によっては、食らっても何をされたか分からない」状態だった。
///
/// 今は Health.AnyDamageApplied（ダメージの最終地点）を購読する。
/// 無敵・吸収・パリィで弾かれた接触では発火しない（そこまで到達しない）。
/// </summary>
public static class PlayerHitImpact
{
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// 被弾の手応えを実際に鳴らした瞬間（二重報告・連打の間引き後）に1回だけ飛ぶ。
    /// 引数は (殴られた位置, 重さ 0-1, とどめか)。被弾音（PlayerHurtSfx）がここを聞く。
    /// </summary>
    public static event System.Action<Vector3, float, bool> Played;

    // --- ヒットストップ ---
    /// <summary>かすり傷で止まる時間（秒・実時間）。</summary>
    public static float HitStopSecondsMin { get; set; } = 0.09f;
    /// <summary>大技をまともに食らったときに止まる時間（秒・実時間）。</summary>
    public static float HitStopSecondsMax { get; set; } = 0.38f;

    /// <summary>止まっている間のタイムスケール。かすり傷は浅く、大技はほぼ完全停止。</summary>
    public static float HitStopTimeScaleLight { get; set; } = 0.06f;
    public static float HitStopTimeScaleHeavy { get; set; } = 0.01f;

    /// <summary>
    /// 止め終わったあと、等速に戻るまでのスローの長さ（秒・実時間）。0 で即復帰。
    /// 遅いところを長めに舐めて戻すので、止まっていたことが戻り際にもう一度伝わる。
    /// 重い一撃ほど長く引きずる。
    /// </summary>
    public static float HitStopRecoverSecondsMin { get; set; } = 0.05f;
    public static float HitStopRecoverSecondsMax { get; set; } = 0.26f;

    // --- カメラ ---
    /// <summary>殴られた向きへカメラが押される距離（m）。軽い一撃／重い一撃。</summary>
    public static float CameraKickDistanceMin { get; set; } = 0.25f;
    public static float CameraKickDistanceMax { get; set; } = 1.05f;
    /// <summary>カメラが戻りきるまでの秒数。</summary>
    public static float CameraKickSeconds { get; set; } = 0.32f;

    /// <summary>方向つきの一撃に重ねる細かい震え。</summary>
    public static float CameraShakeAmplitudeMin { get; set; } = 0.10f;
    public static float CameraShakeAmplitudeMax { get; set; } = 0.40f;
    public static float CameraShakeSeconds { get; set; } = 0.30f;

    /// <summary>
    /// 最大 HP の何割を一撃で持っていかれたら「最大の重さ」として扱うか。
    /// 0.15 なら、HP 100 のときに 15 ダメージで演出が振り切れる。
    /// 量そのものではなく割合で測るので、最大 HP が伸びても線引きがずれない。
    /// </summary>
    public static float HeavyHitFraction { get; set; } = 0.15f;

    /// <summary>最大 HP が分からない経路のための、量そのものでの線引き。</summary>
    public static float HeavyHitDamage { get; set; } = 15f;

    /// <summary>
    /// 連続で食らったときに演出を鳴らし直せるまでの最短間隔（秒・実時間）。
    ///
    /// 敵が複数いると同じフレームに2発3発と入ることがある。
    /// そのたびにヒットストップを掛け直すと、痛いのではなく「カクついた」ように見える。
    /// </summary>
    public static float MinIntervalSeconds { get; set; } = 0.30f;

    static bool _hooked;
    static float _lastPlayedTimeUnscaled = -999f;
    /// <summary>直前に鳴らした一撃で、殴られた向きが分かっていたか。</summary>
    static bool _lastHadDirection;

    /// <summary>直前に鳴らした一撃で、世界を止めていた長さ（秒・実時間）。</summary>
    static float _lastStopSeconds;

    /// <summary>直前に鳴らした一撃の重さ（0-1）。後から向きだけ足すときに使う。</summary>
    static float _lastHeavy01;


    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // ドメインリロードを切っていると static が持ち越されるので、明示的に戻す。
        // 特に時刻は、前回セッションの大きな値が残ると再生直後に演出が出なくなる。
        _hooked = false;
        _lastPlayedTimeUnscaled = -999f;
        _lastHadDirection = false;
        _lastStopSeconds = 0f;
        _lastHeavy01 = 0f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        if (_hooked)
            return;

        _hooked = true;

        // 本命。どの攻撃であっても、実際に HP が減ればここに来る。
        // 二重購読を防ぐため、必ず外してから付ける。
        Health.AnyDamageApplied -= HandleAnyDamageApplied;
        Health.AnyDamageApplied += HandleAnyDamageApplied;

        // 近接だけは「殴った敵そのもの」が分かる。
        // 近接のダメージ文脈には攻撃者が入っていないので、
        // カメラを押す向きを後から足すためだけに残す（Report のコメント参照）。
        MeleeDamageHitbox.EnemyHitPlayer -= HandleEnemyHitPlayer;
        MeleeDamageHitbox.EnemyHitPlayer += HandleEnemyHitPlayer;
    }

    /// <summary>
    /// ダメージの最終地点。防御・無敵・吸収・パリィ・カットシーン遮断のゲートを
    /// すべて抜けて、実際に HP が減った瞬間だけ飛ぶ。
    /// ここで拾っておけば、新しい敵や新しい攻撃を足しても呼び忘れが起きない。
    /// </summary>
    static void HandleAnyDamageApplied(Health victim, float dealt, DamageHitContext context)
    {
        if (victim == null || !victim.CompareTag("Player"))
            return;

        // 毒・火傷などの継続ダメージでは止めない。
        // 毎秒世界が止まると、痛いのではなく処理落ちに見える。
        // 画面ふちの赤フラッシュ（PlayerDamageScreenEdgeFeedback）と同じ線引き。
        if (context.IsDamageOverTime)
            return;

        // 殴られた向き。攻撃者が分かればそれを、分からなければ当たった点を使う。
        // どちらも無ければ向き無しで鳴らす（止まるだけでも「食らった」は伝わる）。
        Vector3? from = null;
        if (context.DamageSource != null)
            from = context.DamageSource.position;
        else if (context.WorldHitPoint.HasValue)
            from = context.WorldHitPoint.Value;

        // とどめかどうか。AnyDamageApplied は dead フラグが立つ直前に飛ぶので、
        // 残り HP を見て判定する。
        bool lethal = victim.CurrentHealth <= 0f;

        Report(victim.transform.position, from, dealt, victim.maxHealth, lethal);
    }

    static void HandleEnemyHitPlayer(Transform attacker, Health victim, float dealt)
    {
        // 近接ヒットボックスは仲間（Companion）にも当たる。演出はプレイヤーのときだけ。
        if (victim == null || !victim.CompareTag("Player"))
            return;

        if (attacker == null)
            return;

        // ここに来る時点で HandleAnyDamageApplied が既に鳴らしている。
        // 近接は攻撃者が分かる唯一の経路なので、向きだけを足しに来る形になる。
        Report(victim.transform.position, attacker.position, dealt, victim.maxHealth, victim.CurrentHealth <= 0f);
    }

    /// <summary>
    /// 被弾の手応えを再生する。
    ///
    /// 近接は上の <see cref="HandleEnemyHitPlayer"/> 経由で自動的に呼ばれる。
    /// 遠距離弾のように専用のダメージ経路を持つものは、
    /// TakeDamage の直後にここを直接呼ぶこと。
    /// </summary>
    /// <param name="victimPosition">殴られた側の位置。</param>
    /// <param name="attackerPosition">殴った側の位置。カメラを押す向きを決めるのに使う。</param>
    /// <param name="dealt">実際に減った HP。演出の強さに使う。</param>
    /// <summary>
    /// 被弾の手応えを再生する。
    ///
    /// 通常は <see cref="HandleAnyDamageApplied"/> 経由で自動的に呼ばれるので、
    /// 新しい攻撃を作るときにここを呼ぶ必要はない。
    /// </summary>
    /// <param name="victimPosition">殴られた側の位置。</param>
    /// <param name="attackerPosition">殴った側の位置。カメラを押す向きを決めるのに使う。不明なら null。</param>
    /// <param name="dealt">実際に減った HP。演出の強さに使う。</param>
    /// <param name="victimMaxHealth">殴られた側の最大 HP。0 なら量そのもので重さを測る。</param>
    /// <param name="lethal">この一撃で倒れたか。倒れたなら常に最大の重さで鳴らす。</param>
    public static void Report(
        Vector3 victimPosition,
        Vector3? attackerPosition,
        float dealt,
        float victimMaxHealth = 0f,
        bool lethal = false)
    {
        if (!Enabled || dealt <= 0f)
            return;

        // 水平だけ取る。上下に押すと地面や天井が見えて何が起きたか分からなくなる。
        Vector3 away = Vector3.zero;
        bool hasDirection = false;
        if (attackerPosition.HasValue)
        {
            away = victimPosition - attackerPosition.Value;
            away.y = 0f;
            hasDirection = away.sqrMagnitude > 1e-6f;
            if (hasDirection)
                away = away.normalized;
        }

        float heavy01 = ResolveHeaviness(dealt, victimMaxHealth, lethal);

        // 同じ一撃が2回届くことがある。まずダメージ確定で鳴り、そのあと近接イベントが
        // 「殴ったのはこいつ」と教えに来る。二重に止めるとカクついて見えるので、
        // 2回目は向きが新しく分かったときだけカメラを押して帰る。
        // 敵が複数いて本当に連続で食らった場合も、ここで間引かれる。
        if (Time.unscaledTime - _lastPlayedTimeUnscaled < MinIntervalSeconds)
        {
            if (hasDirection && !_lastHadDirection)
            {
                _lastHadDirection = true;

                // まだ止めている最中なら、明けるまで待ってから押す（下の理由と同じ）。
                float remaining = Mathf.Max(
                    0f,
                    _lastPlayedTimeUnscaled + _lastStopSeconds - Time.unscaledTime);
                Vector3 lateDirection = away;
                float lateDistance = Mathf.Lerp(CameraKickDistanceMin, CameraKickDistanceMax, _lastHeavy01);

                Runner.Ensure().After(
                    remaining,
                    () => GameplayCameraShake.Kick(lateDirection, lateDistance, CameraKickSeconds));
            }

            return;
        }

        _lastPlayedTimeUnscaled = Time.unscaledTime;
        _lastHadDirection = hasDirection;

        // 音はヒットストップの頭で鳴らす。AudioSource は timeScale で止まらないので、
        // 止まった画面の中で「ドスッ」だけが響く。
        var played = Played;
        if (played != null)
            played(victimPosition, heavy01, lethal);

        // --- 1. 時間を止める ---
        // 重い一撃ほど「長く」「深く」止まり、「長く」引きずって戻る。
        // 3つとも同じ heavy01 で振るので、かすり傷と大技がはっきり別物になる。
        float stopSeconds = Mathf.Lerp(HitStopSecondsMin, HitStopSecondsMax, heavy01);
        float stopScale = Mathf.Lerp(HitStopTimeScaleLight, HitStopTimeScaleHeavy, heavy01);
        float recoverSeconds = Mathf.Lerp(HitStopRecoverSecondsMin, HitStopRecoverSecondsMax, heavy01);

        _lastStopSeconds = stopSeconds;
        _lastHeavy01 = heavy01;
        CombatHitStop.Request(stopSeconds, stopScale, recoverSeconds);

        // --- 2. 止めが明けてから、殴られた向きへカメラを突き飛ばす ---
        //
        // GameplayCameraShake は実時間（unscaled）で回っている。
        // つまり世界を止めている間もカメラだけは揺れ続ける ―― これが
        // 「止まったかどうか分からない」の正体だった。画面で一番大きく動く物が
        // 止まっていないので、止めが揺れに飲まれて見えない。
        //
        // 止めのあいだは画面ごと完全に固まらせ、明けた瞬間に吹っ飛ばす。
        // 吹っ飛び（PlayerKnockbackController）も timeScale で止まっていて
        // 同じ瞬間に動き出すので、溜めてから爆発する形が揃う。
        float kickDistance = Mathf.Lerp(CameraKickDistanceMin, CameraKickDistanceMax, heavy01);
        float shakeAmplitude = Mathf.Lerp(CameraShakeAmplitudeMin, CameraShakeAmplitudeMax, heavy01);
        float shakeRoughness = Mathf.Lerp(0.7f, 1.6f, heavy01);
        Vector3 kickDirection = away;
        bool shouldKick = hasDirection;

        Runner.Ensure().After(stopSeconds, () =>
        {
            if (shouldKick)
                GameplayCameraShake.Kick(kickDirection, kickDistance, CameraKickSeconds);

            GameplayCameraShake.Impulse(shakeAmplitude, CameraShakeSeconds, 32f, shakeRoughness);
        });
    }

    /// <summary>
    /// 一撃の重さ（0-1）。演出の長さ・深さ・カメラの強さをすべてこれ一つで振る。
    /// </summary>
    static float ResolveHeaviness(float dealt, float victimMaxHealth, bool lethal)
    {
        // とどめは常に最大。実際に減った HP は残り分しかないので、
        // 量で素直に測ると「死んだ一撃が一番軽い」という逆転が起きる。
        if (lethal)
            return 1f;

        // 量そのものではなく、最大 HP の何割を持っていかれたかで測る。
        // 最大 HP が伸びても線引きがずれない。
        float reference = victimMaxHealth > 1f
            ? victimMaxHealth * Mathf.Max(0.01f, HeavyHitFraction)
            : HeavyHitDamage;

        float raw01 = Mathf.Clamp01(dealt / Mathf.Max(1f, reference));

        // 直線で振ると中くらいの一撃ばかりになって、軽い／重いの差が出ない。
        // S 字にすると、かすり傷は本当に軽く、大技は本当に重くなる。
        return Mathf.SmoothStep(0f, 1f, raw01);
    }

    /// <summary>
    /// 止めが明けるのを実時間で待つためだけの入れ物。
    /// PlayerHitImpact は static なのでコルーチンを持てない。
    /// </summary>
    sealed class Runner : MonoBehaviour
    {
        static Runner _instance;

        public static Runner Ensure()
        {
            if (_instance != null)
                return _instance;

            var host = new GameObject(nameof(PlayerHitImpact) + nameof(Runner))
            {
                hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
            };

            _instance = host.AddComponent<Runner>();
            DontDestroyOnLoad(host);
            return _instance;
        }

        public void After(float delayUnscaled, System.Action action)
        {
            if (action == null)
                return;

            if (delayUnscaled <= 0f)
            {
                action();
                return;
            }

            StartCoroutine(CoAfter(delayUnscaled, action));
        }

        IEnumerator CoAfter(float delayUnscaled, System.Action action)
        {
            yield return new WaitForSecondsRealtime(delayUnscaled);
            action();
        }
    }
}
