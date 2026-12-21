using System;
using UnityEngine;

/// <summary>
/// この吸収ウィンドウを開いたのが誰か。
///
/// 判定式（A/B/T）は共通のまま、絵と演出だけを出し分けるために使う。
/// 例: <see cref="PlayerDimDecoy"/> はドレインホール由来のキャストではホログラムを出さない。
/// </summary>
public enum AbsorbCastSource
{
    /// <summary>ウィンドウが開いていない。</summary>
    None,

    /// <summary>DIM DECOY スキル（その場に凍結した Box を置く）。</summary>
    Decoy,

    /// <summary>ドレインホール（手元からカーソルの方向へ、開きながら押し出す Box）。</summary>
    DrainHole,
}

/// <summary>
/// 吸収判定のタイミング状態（ウィンドウ開始時刻・猶予・成功後 i-frames）。
///
/// かつては回避モーションがこのウィンドウを開いていた（ジャスト回避）が、
/// 現在の起動元はドレインホールと DIM DECOY の2つだけ。回避はただの回避になっている。
/// </summary>
public static class PlayerAbsorbState
{
    public static event Action OnAbsorbWindowOpened;
    public static event Action OnAbsorbSuccess;
    /// <summary>攻撃してきた敵ルート（無ければ null）。正面移動などに使う。</summary>
    public static event Action<Transform> OnAbsorbSuccessWithDealer;

    public static float WindowOpenedAtUnscaled { get; private set; }

    /// <summary>
    /// 先行入力の許容幅（実時間）。ウィンドウを開いてからこの秒数以内に
    /// 「当たるはずだった瞬間」が来ないと不成立。実質の難易度つまみ。
    /// </summary>
    public static float AbsorbWindowSeconds { get; set; } = 0.50f;

    /// <summary>ウィンドウを開いた瞬間に凍結した危険 Box（ワールド座標）。「そこに居続けた場合」の再現に使う。</summary>
    public static Bounds AbsorbBoxBounds { get; private set; }

    /// <summary>判定 Box を保持しているか（＝吸収判定の対象が進行中）。</summary>
    public static bool HasAbsorbBox { get; private set; }

    /// <summary>今開いているウィンドウを誰が開いたか。演出の出し分け用。</summary>
    public static AbsorbCastSource ActiveCastSource { get; private set; } = AbsorbCastSource.None;

    /// <summary>
    /// 判定 Box を外部が毎フレーム動かしているか。
    /// true のときは「凍結したスナップショット」ではなく「動く判定体」になっている。
    /// </summary>
    public static bool BoxIsExternallyDriven { get; private set; }

    // ── 向きを持った判定 Box ───────────────────────
    //
    // Bounds はワールド軸沿いの箱しか表せない。斜めを向いた薄い箱をそれで包むと、
    // 厚み 0.6m の箱が 2.6m に膨らむ（yaw 45° で体積 2.8 倍）。
    // カーソル照準は真正面以外を向くのが普通なので、これは常時起きる。
    //
    // そこで、AABB は「粗い足切り」としてそのまま残し、
    // 向きと大きさを別に持っておいて、当たったかどうかはそちらで決める。

    /// <summary>向きを持った判定 Box を持っているか。false なら AABB だけで判定する。</summary>
    public static bool HasOrientedCastBox { get; private set; }

    /// <summary>向きを持った判定 Box の向き。</summary>
    public static Quaternion OrientedCastBoxRotation { get; private set; } = Quaternion.identity;

    /// <summary>向きを持った判定 Box の大きさ（ローカル軸に沿った辺の長さ）。</summary>
    public static Vector3 OrientedCastBoxSize { get; private set; }

    [Tooltip("吸収成功後に追加無敵を付ける秒数（実時間）。0 で成功した1ヒットのみ無効化。")]
    public static float AbsorbIFrameAfterSuccessSeconds { get; set; } = 0.3f;
    public static float AbsorbSlowdownScale { get; set; } = 0.18f;
    public static float AbsorbSlowdownDurationUnscaled { get; set; } = 1.1f;

    /// <summary>
    /// スロー終了時、通常速度へ戻すのにかける時間（実時間）。
    /// 0 だとスナップで戻り、実際の長さより短く感じる。
    /// 全体の長さのうち末尾のこの秒数を使って滑らかに戻す。
    /// </summary>
    public static float AbsorbSlowdownRecoverSecondsUnscaled { get; set; } = 0.35f;
    public static bool EnableDebugLog { get; set; }
    public static bool EnableAbsorbSlowdown { get; set; } = true;

    static float _absorbIFramesUntilUnscaled;
    static float _slowdownRestoreAtUnscaled;
    static float _slowdownSavedTimeScale = 1f;
    static float _slowdownSavedFixedDeltaTime = 0.02f;
    static bool _absorbWindowOpen;
    static bool _pendingSlowdownAfterDodgeEnds;
    static bool _slowdownHoldActive;
    static float _slowdownHoldStartedUnscaled;
    static float DodgeEndedAtUnscaled;
    static Transform _lastAbsorbDealer;
    static string _lastAbsorbStealAttackId;
    static Component _lastAbsorbThreatSource;
    static AbsorbKind _lastAbsorbKind;

    /// <summary>直近の吸収で何を吸ったか。</summary>
    public static AbsorbKind LastAbsorbKind => _lastAbsorbKind;

    // ---- 吸収の入口の下ごしらえ（2026-10-16）----

    /// <summary>dealer を敵 1 体の本体に直す。敵でなければそのまま。敵を何体も抱えた入れ物なら null。</summary>
    static Transform NormalizeDealer(Transform dealer)
    {
        if (dealer == null)
            return null;
        Transform enemy = CombatRoot.EnemyBodyOrNull(dealer);
        if (enemy != null)
            return enemy;
        if (CombatRoot.IsContainerOfEnemies(dealer))
        {
            Debug.LogWarning($"[PlayerAbsorb] 吸った相手が部屋の親（{dealer.name}）になっていた。敵 1 体に絞れないので相手なしとして扱う。");
            return null;
        }
        return dealer;
    }

    static AbsorbKind InferKind(string stealAttackId, Component threatSource)
    {
        if (threatSource is EnemyRangedProjectile)
            return AbsorbKind.Projectile;
        if (threatSource is MeleeDamageHitbox)
            return AbsorbKind.Melee;
        if (!string.IsNullOrEmpty(stealAttackId) && stealAttackId.EndsWith("_Cast", StringComparison.Ordinal))
            return AbsorbKind.Circle;
        return AbsorbKind.Unknown;
    }

    // 「同じ詠唱」の印: (敵, その敵の何回目の攻撃か)。弾は 1 発ずつ別。
    static readonly System.Collections.Generic.Dictionary<long, float> s_recentAbsorbs =
        new System.Collections.Generic.Dictionary<long, float>();
    static readonly System.Collections.Generic.List<long> s_expired = new System.Collections.Generic.List<long>();
    const float DuplicateMemorySeconds = 8f;

    /// <summary>魔法陣・体（＝詠唱）を、同じ攻撃のうちに 2 回吸おうとしていないか。初回なら覚えて false。</summary>
    static bool IsDuplicateAbsorb(Transform dealer, AbsorbKind kind, Component threatSource)
    {
        if (dealer == null || (kind != AbsorbKind.Circle && kind != AbsorbKind.Body))
            return false;

        float now = Time.unscaledTime;
        s_expired.Clear();
        foreach (var kv in s_recentAbsorbs)
            if (now - kv.Value > DuplicateMemorySeconds)
                s_expired.Add(kv.Key);
        for (int i = 0; i < s_expired.Count; i++)
            s_recentAbsorbs.Remove(s_expired[i]);

        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(dealer);
        // 攻撃中（BeginAttack〜EndAttack）なら、その攻撃の通し番号で見分ける。
        // 攻撃を名乗らないもの（罠など）は、1 秒以内の 2 回目だけを同じとみなす。
        bool inAttack = reward != null && !string.IsNullOrEmpty(reward.ActiveAttackId);
        int serial = inAttack ? reward.AttackSerial : -1 - Mathf.FloorToInt(now);
        long key = ((long)dealer.GetInstanceID() << 32) ^ (uint)serial;
        if (s_recentAbsorbs.ContainsKey(key))
            return true;
        s_recentAbsorbs[key] = now;
        return false;
    }

    /// <summary>テスト用: 二重吸収の記憶を消す。</summary>
    public static void ClearAbsorbMemoryForTests() => s_recentAbsorbs.Clear();

    public static bool PlayerAbsorbIFramesActive =>
        Time.unscaledTime < _absorbIFramesUntilUnscaled;

    /// <summary>直近の吸収成功で渡された奪取用 attackId（無ければ null）。</summary>
    public static string LastAbsorbStealAttackId => _lastAbsorbStealAttackId;

    /// <summary>
    /// 直近の吸収成功で実際に飲んだ脅威の本体
    /// （<see cref="EnemyRangedProjectile"/> か <see cref="MeleeDamageHitbox"/>）。
    /// 「飲んだ1発だけを消す」中断で使う。
    /// </summary>
    public static Component LastAbsorbThreatSource => _lastAbsorbThreatSource;

    /// <summary>吸収演出の世界スロー中（プレイヤーは <see cref="PlayerMotionDeltaTime"/> で通常速度）。</summary>
    public static bool IsWorldSlowdownActive =>
        _slowdownHoldActive
        || (_slowdownRestoreAtUnscaled > 0f && Time.unscaledTime < _slowdownRestoreAtUnscaled);

    /// <summary>プレイヤー移動・アニメ用 Δt。世界スロー中は実時間。</summary>
    public static float PlayerMotionDeltaTime =>
        IsWorldSlowdownActive ? Time.unscaledDeltaTime : Time.deltaTime;

    /// <summary>
    /// プレイヤー操作タイマー用の現在時刻。常に実時間（世界スロー中も壁時計）。
    /// Time.time と混ぜるとスロー開始でロックが伸びるため、設定・判定ともこちらを使う。
    /// </summary>
    public static float PlayerClockTime => Time.unscaledTime;

    public static Transform LastAbsorbDealer => _lastAbsorbDealer;

    /// <summary>
    /// 吸収ウィンドウを開き、プレイヤーの危険 Box をその場で凍結する。
    /// DIM DECOY のように「置いた場所で待つ」判定体が通る入口。
    /// </summary>
    public static void OpenAbsorbWindow(AbsorbCastSource source)
    {
        ActiveCastSource = source;
        BoxIsExternallyDriven = false;
        HasOrientedCastBox = false;
        WindowOpenedAtUnscaled = Time.unscaledTime;
        DodgeEndedAtUnscaled = 0f;
        _absorbWindowOpen = true;
        CaptureAbsorbBoxFromPlayerZone();
        OnAbsorbWindowOpened?.Invoke();
    }

    /// <summary>
    /// 吸収ウィンドウを開き、判定 Box を「外部が毎フレーム動かす」モードにする。
    ///
    /// 凍結スナップショットでは表せない、動く判定体（ドレインホールのように手元から前方へ
    /// 拡大しながら押し出される Box）のための入口。
    /// 開いたあとは毎フレーム <see cref="UpdateExternalCastBounds"/> を呼び続けること。
    /// 呼ぶのをやめても T（<see cref="AbsorbWindowSeconds"/>）で自然に閉じる。
    ///
    /// 判定式そのもの（<see cref="PlayerAbsorbResolver"/> の A / B / T）は一切変えない。
    /// あちらは <see cref="AbsorbBoxBounds"/> を読むだけなので、中身が動いても素通しで動く。
    /// </summary>
    public static void OpenAbsorbWindowWithMovingBox(AbsorbCastSource source, Bounds bounds)
    {
        ActiveCastSource = source;
        BoxIsExternallyDriven = true;
        HasOrientedCastBox = false;
        WindowOpenedAtUnscaled = Time.unscaledTime;
        DodgeEndedAtUnscaled = 0f;
        _absorbWindowOpen = true;
        AbsorbBoxBounds = bounds;
        HasAbsorbBox = bounds.size.sqrMagnitude > 0f;
        OnAbsorbWindowOpened?.Invoke();
    }

    /// <summary>
    /// 向きを持った判定 Box でウィンドウを開く。
    ///
    /// AABB（<see cref="AbsorbBoxBounds"/>）は包む形で自動計算され、粗い足切りに使われる。
    /// 実際に当たったかどうかは向き付きの箱で決まるので、斜めを向いても判定が膨らまない。
    /// </summary>
    public static void OpenAbsorbWindowWithMovingBox(
        AbsorbCastSource source, Vector3 center, Quaternion rotation, Vector3 size)
    {
        OpenAbsorbWindowWithMovingBox(source, BuildEnclosingBounds(center, rotation, size));
        SetOrientedCastBox(rotation, size);
    }

    /// <summary>
    /// 動く判定体の現在位置・大きさを更新する。
    /// <see cref="OpenAbsorbWindowWithMovingBox"/> で開いたウィンドウが生きている間だけ効く。
    /// </summary>
    public static void UpdateExternalCastBounds(Bounds bounds)
    {
        if (!BoxIsExternallyDriven || !_absorbWindowOpen)
            return;

        AbsorbBoxBounds = bounds;
        HasAbsorbBox = bounds.size.sqrMagnitude > 0f;
    }

    /// <summary>向きを持った判定 Box の現在位置・向き・大きさを更新する。</summary>
    public static void UpdateExternalCastBox(Vector3 center, Quaternion rotation, Vector3 size)
    {
        if (!BoxIsExternallyDriven || !_absorbWindowOpen)
            return;

        UpdateExternalCastBounds(BuildEnclosingBounds(center, rotation, size));
        SetOrientedCastBox(rotation, size);
    }

    static void SetOrientedCastBox(Quaternion rotation, Vector3 size)
    {
        OrientedCastBoxRotation = rotation;
        OrientedCastBoxSize = size;
        HasOrientedCastBox = size.sqrMagnitude > 0f;
    }

    /// <summary>向きを持った箱を、ワールド軸沿いの箱で包む（粗い足切り用）。</summary>
    public static Bounds BuildEnclosingBounds(Vector3 center, Quaternion rotation, Vector3 size)
    {
        Vector3 half = size * 0.5f;
        Vector3 right = rotation * Vector3.right;
        Vector3 up = rotation * Vector3.up;
        Vector3 forward = rotation * Vector3.forward;

        Vector3 extents = new(
            Mathf.Abs(right.x) * half.x + Mathf.Abs(up.x) * half.y + Mathf.Abs(forward.x) * half.z,
            Mathf.Abs(right.y) * half.x + Mathf.Abs(up.y) * half.y + Mathf.Abs(forward.y) * half.z,
            Mathf.Abs(right.z) * half.x + Mathf.Abs(up.z) * half.y + Mathf.Abs(forward.z) * half.z);

        return new Bounds(center, extents * 2f);
    }

    /// <summary>
    /// ウィンドウを開いた瞬間のプレイヤー危険 Box をワールド座標で凍結する。
    /// 以後は動かさない（「そこに立ち続けていたら当たっていたか」を測るため）。
    /// </summary>
    static void CaptureAbsorbBoxFromPlayerZone()
    {
        HasAbsorbBox = false;
        PlayerAbsorbZone zone = PlayerAbsorbZone.PlayerZone;
        if (zone == null || !zone.TryGetDangerBoxBounds(out Bounds bounds))
            return;

        AbsorbBoxBounds = bounds;
        HasAbsorbBox = true;
    }

    /// <summary>
    /// 回避モーション終了。吸収ウィンドウ自体は回避と無関係だが、
    /// 回避中に成立した吸収のスローだけはモーション終了まで待たせている。
    /// </summary>
    public static void NotifyDodgeMotionEnded()
    {
        DodgeEndedAtUnscaled = Time.unscaledTime;
        if (!_pendingSlowdownAfterDodgeEnds)
            return;

        _pendingSlowdownAfterDodgeEnds = false;
        ApplySlowdownIfEnabled();
    }

    /// <summary>吸収ウィンドウを閉じる（成功・時間切れ・中断で共通）。</summary>
    /// <summary>確かめ用: ドレインホールの判定窓が閉じられたら、誰が閉じたかを出す。</summary>
    public static bool DebugTraceClose;

    public static void CloseAbsorbWindow()
    {
        if (DebugTraceClose && ActiveCastSource == AbsorbCastSource.DrainHole)
            Debug.Log($"[AbsorbClose] CloseAbsorbWindow opened={WindowOpenedAtUnscaled:F3} now={Time.unscaledTime:F3} T={AbsorbWindowSeconds:F3} frame={Time.frameCount}\n" + System.Environment.StackTrace);
        _absorbWindowOpen = false;
        HasAbsorbBox = false;
        BoxIsExternallyDriven = false;
        HasOrientedCastBox = false;
        ActiveCastSource = AbsorbCastSource.None;
        WindowOpenedAtUnscaled = 0f;
    }

    /// <summary>ウィンドウを開いてからの経過秒（実時間）。開いていなければ負値。</summary>
    public static float SecondsSinceWindowOpened =>
        WindowOpenedAtUnscaled > 0f ? Time.unscaledTime - WindowOpenedAtUnscaled : -1f;

    /// <summary>条件 T: 先行入力の許容幅の内側にいるか。</summary>
    public static bool IsWithinAbsorbWindow()
    {
        if (WindowOpenedAtUnscaled <= 0f)
            return false;

        // FixedUpdate の中で Time.unscaledTime を読むと、物理の時計（fixedUnscaledTime）が返ってきて
        // Update で開いた時刻より少し前になる。以前はこの「負の経過」を窓の外とみなして閉じていた ――
        // 飛んでいる弾（EnemyRangedProjectile.FixedUpdate）が窓を見るたびに、開いた直後の窓が閉じられ、
        // ウィザードの火球・氷槍が一度も吸えなかった（2026-11-15 本人「全然吸えない」）。負は 0 として扱う。
        float since = Mathf.Max(0f, Time.unscaledTime - WindowOpenedAtUnscaled);
        return since <= Mathf.Max(0.02f, AbsorbWindowSeconds);
    }

    /// <summary>今回のキャストで吸収判定がまだ1回だけ可能（成功後は次のキャストまで閉じる）。</summary>
    public static bool IsAbsorbWindowActive()
    {
        if (!_absorbWindowOpen)
            return false;

        if (!IsWithinAbsorbWindow())
        {
            CloseAbsorbWindow();
            return false;
        }

        return true;
    }

    /// <summary>指定秒だけ吸収の無敵を延ばす（2026-10-20・初めて魔法を覚える演出の明けなど）。</summary>
    public static void ArmIFramesFor(float seconds)
    {
        if (seconds <= 0f) return;
        float end = Time.unscaledTime + seconds;
        if (end > _absorbIFramesUntilUnscaled)
            _absorbIFramesUntilUnscaled = end;
    }

    public static void ArmAbsorbIFrames()
    {
        if (AbsorbIFrameAfterSuccessSeconds <= 0f)
            return;

        float end = Time.unscaledTime + AbsorbIFrameAfterSuccessSeconds;
        if (end > _absorbIFramesUntilUnscaled)
            _absorbIFramesUntilUnscaled = end;
    }

    public static void NotifyAbsorbSuccess() =>
        NotifyAbsorbSuccess(null, null);

    public static void NotifyAbsorbSuccess(Transform dealerRoot) =>
        NotifyAbsorbSuccess(dealerRoot, null);

    public static void NotifyAbsorbSuccess(Transform dealerRoot, string stealAttackId) =>
        NotifyAbsorbSuccess(dealerRoot, stealAttackId, null);

    public static void NotifyAbsorbSuccess(
        Transform dealerRoot, string stealAttackId, Component threatSource) =>
        NotifyAbsorbSuccess(dealerRoot, stealAttackId, threatSource, AbsorbKind.Unknown);

    /// <summary>
    /// 吸収の入口（2026-10-16 から、吸う経路はすべてここを通す）。
    /// ・dealer は敵 1 体の本体に直す（部屋の親が来たら誰のものでもない扱いにする）。
    /// ・種類（<see cref="AbsorbKind"/>）を記録する。渡されなければ中身から推し量る。
    /// ・同じ詠唱を 2 回吸わない（魔法陣と体の両方から届く、など）。2 回目は何もしない。
    /// </summary>
    public static void NotifyAbsorbSuccess(
        Transform dealerRoot, string stealAttackId, Component threatSource, AbsorbKind kind)
    {
        dealerRoot = NormalizeDealer(dealerRoot);
        if (kind == AbsorbKind.Unknown)
            kind = InferKind(stealAttackId, threatSource);
        if (IsDuplicateAbsorb(dealerRoot, kind, threatSource))
        {
            if (EnableDebugLog)
                Debug.Log($"[PlayerAbsorb] 同じ詠唱をもう一度吸ったので無視: dealer={dealerRoot?.name} kind={kind}");
            return;
        }
        _lastAbsorbKind = kind;
        _absorbWindowOpen = false;
        HasAbsorbBox = false;
        BoxIsExternallyDriven = false;
        HasOrientedCastBox = false;
        _lastAbsorbDealer = dealerRoot;
        _lastAbsorbStealAttackId = stealAttackId;
        _lastAbsorbThreatSource = threatSource;
        // 手応えの段（妖精・魔法陣・弾・大きい弾・ギリギリ）を決める。スローの長さもこれで変わる（2026-10-19）
        AbsorbFeel.Classify(kind, threatSource, stealAttackId, dealerRoot);
        ArmAbsorbIFrames();
        QueueSlowdownAfterDodgeIfEnabled();
        if (EnableDebugLog)
        {
            Debug.Log(
                $"[PlayerAbsorb] Success — damage negated. slow={EnableAbsorbSlowdown} " +
                $"pendingAfterDodge={_pendingSlowdownAfterDodgeEnds} dealer={dealerRoot?.name} " +
                $"stealAttackId={stealAttackId} timeScale={Time.timeScale:F2}");
        }
        OnAbsorbSuccess?.Invoke();
        OnAbsorbSuccessWithDealer?.Invoke(dealerRoot);
    }

    /// <summary>正面移動など完了までスローを落とさない。</summary>
    public static void HoldSlowdownUntilReleased()
    {
        if (!EnableAbsorbSlowdown)
            return;

        _slowdownHoldActive = true;
        _slowdownHoldStartedUnscaled = Time.unscaledTime;
        ApplySlowdownIfEnabled(extendDurationUnscaled: -1f);
    }

    /// <summary>ホールド解除後、指定秒数だけスローを延長する。</summary>
    public static void ReleaseSlowdownHoldAndExtend(float freeSecondsUnscaled)
    {
        _slowdownHoldActive = false;
        _slowdownHoldStartedUnscaled = 0f;
        if (!EnableAbsorbSlowdown)
        {
            ForceRestoreTimeScale();
            return;
        }

        ApplySlowdownIfEnabled(Mathf.Max(0.05f, freeSecondsUnscaled));
    }

    /// <summary>
    /// スキル奪取演出用。既にスロー中なら終了時刻を延ばし、そうでなければ短くスローを掛ける。
    /// </summary>
    public static void ExtendSlowdownUnscaled(float extraSecondsUnscaled)
    {
        if (!EnableAbsorbSlowdown)
            return;

        float extra = Mathf.Max(0.05f, extraSecondsUnscaled);
        if (IsWorldSlowdownActive && !_slowdownHoldActive && _slowdownRestoreAtUnscaled > Time.unscaledTime)
        {
            _slowdownRestoreAtUnscaled += extra;
            return;
        }

        ApplySlowdownIfEnabled(extra);
    }

    /// <summary>正面移動などが中断されたときにホールドを解除して復帰する。</summary>
    public static void CancelSlowdownHoldAndRestore()
    {
        _slowdownHoldActive = false;
        _slowdownHoldStartedUnscaled = 0f;
        _pendingSlowdownAfterDodgeEnds = false;
        _slowdownRestoreAtUnscaled = Time.unscaledTime;
        ForceRestoreTimeScale();
    }

    static void QueueSlowdownAfterDodgeIfEnabled()
    {
        if (!EnableAbsorbSlowdown)
            return;
        // 段が「スローしない」（妖精）なら掛けない
        AbsorbFeelSettings.Tier feel = AbsorbFeel.Current;
        if (feel != null && feel.slowdownSeconds <= 0f)
            return;

        if (PlayerDodgeController.IsDodging)
        {
            _pendingSlowdownAfterDodgeEnds = true;
            return;
        }

        ApplySlowdownIfEnabled();
    }

    static void ApplySlowdownIfEnabled(float extendDurationUnscaled = -1f)
    {
        if (!EnableAbsorbSlowdown)
            return;
        // 再生していないとき（エディタのテストで吸収を呼ぶなど）は時間に触らない。
        // エディタで Time.fixedDeltaTime を変えるとプロジェクト設定に残り、テストのたびに 1/4 ずつ縮んで
        // 0.0003125 秒で保存されていた（2026-10-16）。
        if (!Application.isPlaying)
            return;

        bool slowdownExpired = _slowdownRestoreAtUnscaled <= 0f
            || Time.unscaledTime >= _slowdownRestoreAtUnscaled;
        if (slowdownExpired && !_slowdownHoldActive)
        {
            // 通常速度のときだけベースラインとして保存する。
            // ヒットストップ等の他システムがスロー中の値を保存すると、
            // 復帰時にそのスロー値へ戻ってスローが固定されてしまう。
            float current = Time.timeScale > 0f ? Time.timeScale : 1f;
            if (current >= 0.9f)
            {
                _slowdownSavedTimeScale = current;
                _slowdownSavedFixedDeltaTime = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            }
            else if (_slowdownSavedTimeScale < 0.9f)
            {
                _slowdownSavedTimeScale = 1f;
                _slowdownSavedFixedDeltaTime = 0.02f;
            }
        }

        AbsorbFeelSettings.Tier feelTier = AbsorbFeel.Current;
        float scale = Mathf.Clamp(feelTier != null && feelTier.slowdownScale > 0f ? feelTier.slowdownScale : AbsorbSlowdownScale, 0.05f, 1f);
        Time.timeScale = scale;
        Time.fixedDeltaTime = _slowdownSavedFixedDeltaTime * scale
            / (_slowdownSavedTimeScale > 0f ? _slowdownSavedTimeScale : 1f);

        float duration = extendDurationUnscaled > 0f
            ? extendDurationUnscaled
            : Mathf.Max(0.05f, feelTier != null && feelTier.slowdownSeconds > 0f ? feelTier.slowdownSeconds : AbsorbSlowdownDurationUnscaled);

        if (_slowdownHoldActive)
            _slowdownRestoreAtUnscaled = Time.unscaledTime + 3600f;
        else
            _slowdownRestoreAtUnscaled = Time.unscaledTime + duration;
    }

    public static void TickSlowdownRestore()
    {
        if (_slowdownHoldActive)
        {
            if (_slowdownHoldStartedUnscaled > 0f
                && Time.unscaledTime - _slowdownHoldStartedUnscaled > 5f)
            {
                Debug.LogWarning("[PlayerAbsorb] Slowdown hold timed out; forcing restore.");
                CancelSlowdownHoldAndRestore();
            }

            return;
        }

        if (_slowdownRestoreAtUnscaled <= 0f)
            return;

        float remaining = _slowdownRestoreAtUnscaled - Time.unscaledTime;
        if (remaining <= 0f)
        {
            ForceRestoreTimeScale();
            return;
        }

        // 末尾の recover 秒だけ、通常速度へ滑らかに戻す。
        // スナップで戻すと実際の長さより短く感じるため。
        float recover = Mathf.Max(0f, AbsorbSlowdownRecoverSecondsUnscaled);
        if (recover <= 0f || remaining > recover)
            return;

        float baseScale = _slowdownSavedTimeScale >= 0.9f ? _slowdownSavedTimeScale : 1f;
        float slowScale = Mathf.Clamp(AbsorbSlowdownScale, 0.05f, 1f);

        float t = 1f - (remaining / recover);
        t = t * t * (3f - 2f * t);

        float scale = Mathf.Lerp(slowScale, baseScale, t);
        Time.timeScale = scale;
        Time.fixedDeltaTime = (_slowdownSavedFixedDeltaTime > 0f ? _slowdownSavedFixedDeltaTime : 0.02f)
            * scale / baseScale;
    }

    static void ForceRestoreTimeScale()
    {
        // 保存値がスロー値に汚染されていても必ず通常速度へ戻す（スロー固定バグ防止）。
        Time.timeScale = _slowdownSavedTimeScale >= 0.9f ? _slowdownSavedTimeScale : 1f;
        Time.fixedDeltaTime = _slowdownSavedFixedDeltaTime > 0f ? _slowdownSavedFixedDeltaTime : 0.02f;
        _slowdownRestoreAtUnscaled = 0f;
    }

    public static void ClearForDisable()
    {
        if (DebugTraceClose && ActiveCastSource == AbsorbCastSource.DrainHole)
            Debug.Log("[AbsorbClose] ClearForDisable\n" + System.Environment.StackTrace);
        _absorbIFramesUntilUnscaled = 0f;
        _absorbWindowOpen = false;
        HasAbsorbBox = false;
        BoxIsExternallyDriven = false;
        HasOrientedCastBox = false;
        ActiveCastSource = AbsorbCastSource.None;
        _pendingSlowdownAfterDodgeEnds = false;
        _slowdownHoldActive = false;
        _slowdownHoldStartedUnscaled = 0f;
        _lastAbsorbDealer = null;
        _lastAbsorbStealAttackId = null;
        _lastAbsorbThreatSource = null;
        WindowOpenedAtUnscaled = 0f;
        DodgeEndedAtUnscaled = 0f;
        ForceRestoreTimeScale();
    }
}
