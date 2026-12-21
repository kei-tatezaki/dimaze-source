using UnityEngine;

/// <summary>
/// 爪（殴る武器 = ナックル）専用のダッシュ攻撃「裂爪ラッシュ」。
/// 走りの勢いで滑りながら体ごと 2 回転し、回るたびに左右の爪が正面を通って斬る（4 回）。
/// 回り終わりで正面を向き、両手の爪を交差させて斬り下ろす。
/// （2026-09-23 自分: 回転斬り。ルイージの DA は参考だけで、真似はしない）
///
/// ■ 仕組み
/// ダッシュ攻撃（SimpleSwordAttack.DashAttack.cs）の 1 スイングの中に、小さな当たり窓を 5 つ並べる。
/// 窓に入るたびに「このスイングで当てた相手」の記録を消すので、同じ相手に何度も当たる。
///   ・回転斬り 4 回: 軽い（ヒットストップ短め・のけぞりだけ）
///   ・交差斬り 1 回: 重い（3 段目と同じ手応え・ノックバックあり）
///
/// ■ ダメージ（攻撃力 A に対する実際の値。コモンの竜爪ナックルで A = 23）
///   段ごとのばらつき（PlayerCombatDamageVariance）で 1 段目扱いは 80%、3 段目扱いは 140% が掛かるので、
///   下の倍率はそれを割り戻した値にしてある（回転斬り 0.325 × 80% ≒ 0.26A、交差斬り 0.54 × 140% ≒ 0.76A）
///   回転斬り 0.26A × 4 ＝ 1.04A（約 24）
///   交差斬り 0.76A       ＝ 0.76A（約 17）
///   合計 1.80A（約 41） … 普通のダッシュ攻撃（1.5 × 80% ＝ 1.2A ＝ 約 28）の 1.5 倍
///   ・雑魚（HP 60）は 1 回では倒れない。当てたあと 1〜2 発で倒せる
///   ・5 発ぶん当たるので、コンボの流れ（ComboFlow）の倍率が一気に伸びる。これが気持ちよさの本体
///   ・全部当てたとき。滑りで抜けてしまう・途中で相手が死ぬ・複数に散ると下がる
///   ※ 全部当てたとき。滑りで抜けてしまう・途中で相手が死ぬ・複数に散ると下がる
///   ダウンポイント: 回転斬り 0.35 倍 × 4 ＋ 交差斬り 1.2 倍 ＝ 2.6 倍（普通のダッシュ攻撃は 1.5 倍）
///
/// 窓の時間は <see cref="ClawRushTimeline"/>。クリップ（hero_clawRush）もこの表から作るので、
/// 数字を変えたら DIMAZE > Animation > Build Claw Rush Clip で作り直すこと。
/// </summary>
public partial class SimpleSwordAttack
{
    [Header("裂爪ラッシュ（爪のダッシュ攻撃）")]
    [Tooltip("ON: 殴る武器（ナックル）を装備しているときのダッシュ攻撃を、滑りながらの連続引っかきにする。")]
    [SerializeField] bool enableClawRush = true;
    [SerializeField] string clawRushTriggerName = "ClawRush";
    [SerializeField] string clawRushStateName = "ClawRush";

    [Tooltip("回転斬り 1 回のダメージ倍率（攻撃力に対して）。1 段目扱いなので、さらに 80% が掛かる。")]
    [SerializeField, Min(0f)] float clawRushRakeDamageMultiplier = 0.325f;
    [Tooltip("最後の交差斬りのダメージ倍率（攻撃力に対して）。3 段目扱いなので、さらに 140% が掛かる。")]
    [SerializeField, Min(0f)] float clawRushFinisherDamageMultiplier = 0.54f;
    [Tooltip("引っかき 1 回のダウンポイント倍率（武器のダウンポイントに対して）。")]
    [SerializeField, Min(0f)] float clawRushRakeDownPointMultiplier = 0.35f;
    [SerializeField, Min(0f)] float clawRushFinisherDownPointMultiplier = 1.2f;
    [Tooltip("引っかきのヒットストップの倍率（1 段目のヒットストップに掛ける）。4 回止まるので短めにする。")]
    [SerializeField, Range(0f, 1f)] float clawRushRakeHitStopScale = 0.55f;

    [Tooltip("滑る距離の倍率（ダッシュ攻撃の踏み込み距離の元の値に掛ける）。普通のダッシュ攻撃は 2.6。")]
    [SerializeField, Min(0f)] float clawRushLungeDistanceScale = 3.2f;
    [Tooltip("滑る時間の倍率。大きいほど長く滑る。")]
    [SerializeField, Min(0.1f)] float clawRushLungeDurationScale = 1.7f;
    [Tooltip("入力を受け付けない時間（秒・アニメ速度 1 のとき）。普通のダッシュ攻撃は 0.72。")]
    [SerializeField, Min(0f)] float clawRushMinLockSeconds = 1.1f;
    [Tooltip("引っかきのたびに振る音を鳴らす。")]
    [SerializeField] bool clawRushSwingSoundPerRake = true;

    bool _clawRushSwing;

    /// <summary>テスト用。走っていなくてもダッシュ攻撃として 1 回出す（TryFireModelTestAttack のダッシュ版）。</summary>
    public bool TryFireModelTestDashAttack()
    {
        _debugForceDashAttack = true;
        try
        {
            return TryFireModelTestAttack(0);
        }
        finally
        {
            _debugForceDashAttack = false;
        }
    }

    bool _debugForceDashAttack;
    int _clawRushWindowIndex = -1;
    bool _clawRushFinisherNow;

    /// <summary>いまのスイングが裂爪ラッシュか。</summary>
    public bool IsClawRushSwing => _clawRushSwing && _dashAttackSwingActive;

    bool ShouldUseClawRush() =>
        enableClawRush
        && _equippedWeaponData != null
        && _equippedWeaponData.IsPunchWeapon
        && !string.IsNullOrEmpty(clawRushStateName);

    /// <summary>ダッシュ攻撃の開始時に呼ぶ。ラッシュなら滑り・硬直を上書きする。</summary>
    void BeginClawRushIfNeeded(bool dashAttack)
    {
        _clawRushSwing = dashAttack && ShouldUseClawRush();
        _clawRushWindowIndex = -1;
        _clawRushFinisherNow = false;
        if (!_clawRushSwing)
            return;

        SimplePlayerController controller = DashAttackController;
        if (controller != null)
        {
            controller.SetNextAttackLungeDistanceScale(clawRushLungeDistanceScale);
            controller.SetNextAttackLungeDurationScale(clawRushLungeDurationScale);
        }

        attackLockUntil = PlayerAbsorbState.PlayerClockTime
            + Mathf.Max(0f, clawRushMinLockSeconds) / ResolveActiveAttackAnimSpeed();
    }

    void EndClawRush()
    {
        _clawRushSwing = false;
        _clawRushWindowIndex = -1;
        _clawRushFinisherNow = false;
    }

    /// <summary>
    /// 正規化時間 n が当たり窓の中か。窓が変わった瞬間に「当てた相手」の記録を消す（多段ヒット）。
    /// </summary>
    bool TickClawRushWindow(float n)
    {
        int idx = ClawRushTimeline.WindowIndexAtNorm(n);
        if (idx != _clawRushWindowIndex)
        {
            _clawRushWindowIndex = idx;
            if (idx >= 0)
            {
                hitTargetIdsThisSwing.Clear();
                _clawRushFinisherNow = idx == ClawRushTimeline.FinisherWindowIndex;
                if (clawRushSwingSoundPerRake && idx > 0)
                    TryPlayWeaponSpecificSwingSound();
            }
        }

        return idx >= 0;
    }

    /// <summary>ダメージ倍率（攻撃力に対して）。</summary>
    float ClawRushDamageMultiplier =>
        _clawRushFinisherNow ? clawRushFinisherDamageMultiplier : clawRushRakeDamageMultiplier;

    float ClawRushDownPointMultiplier =>
        _clawRushFinisherNow ? clawRushFinisherDownPointMultiplier : clawRushRakeDownPointMultiplier;

    /// <summary>手応え（血・カメラ・ヒットストップ・ノックバック）に使う段。斬り上げは 3 段目扱い。</summary>
    int ClawRushFeedbackStage => _clawRushFinisherNow ? 2 : 0;

    float ClawRushHitStopScale => IsClawRushSwing && !_clawRushFinisherNow ? clawRushRakeHitStopScale : 1f;
}

/// <summary>
/// 裂爪ラッシュの時間割（クリップの秒。クリップは 1.5 秒）。
/// クリップのビルダーと当たり窓の両方がこれを読む。
/// </summary>
public static class ClawRushTimeline
{
    public const float ClipLength = 1.5f;

    /// <summary>回転で爪が正面を通る時刻。右・左・右・左（半回転 0.15 秒）。</summary>
    public static readonly float[] RakeTimes = { 0.2f, 0.35f, 0.5f, 0.65f };

    /// <summary>回転の始まり（この時刻の少し前から逆へひねって溜める）と、半回転にかける時間。</summary>
    public const float SpinStart = 0.12f;
    public const float HalfTurnSeconds = 0.15f;

    /// <summary>交差斬りで両腕が正面を通る時刻。</summary>
    public const float FinisherTime = 0.9f;

    /// <summary>当たり窓の前後（秒）。</summary>
    public const float RakeWindowBefore = 0.04f;
    public const float RakeWindowAfter = 0.05f;
    public const float FinisherWindowBefore = 0.03f;
    public const float FinisherWindowAfter = 0.09f;

    /// <summary>移動へ戻る遷移の開始（正規化）。</summary>
    public const float ExitNorm = 0.74f;

    public static int FinisherWindowIndex => RakeTimes.Length;

    /// <summary>正規化時間 n がどの窓か。窓の外なら -1。</summary>
    public static int WindowIndexAtNorm(float n)
    {
        if (n < 0f)
            return -1;
        float t = n * ClipLength;
        for (int i = 0; i < RakeTimes.Length; i++)
        {
            if (t >= RakeTimes[i] - RakeWindowBefore && t <= RakeTimes[i] + RakeWindowAfter)
                return i;
        }

        if (t >= FinisherTime - FinisherWindowBefore && t <= FinisherTime + FinisherWindowAfter)
            return FinisherWindowIndex;
        return -1;
    }

    public static float FirstWindowNorm => (RakeTimes[0] - RakeWindowBefore) / ClipLength;
    public static float LastWindowNorm => (FinisherTime + FinisherWindowAfter) / ClipLength;
}
