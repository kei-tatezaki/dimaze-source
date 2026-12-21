using UnityEngine;

/// <summary>
/// ダッシュ攻撃（突き）。スプリント中に攻撃入力すると、走りの勢いをそのまま前方へ踏み込む
/// 全身モーションの突きになる。突いたあとは足を大きく開いて踏ん張り、しばらく硬直する。
/// コンボには繋がらない打ち切りの一撃。
/// 本体（SimpleSwordAttack.cs）の攻撃開始・ダメージ計算から呼ばれる。
/// </summary>
public partial class SimpleSwordAttack
{
    [Header("ダッシュ攻撃（スプリント中の突き）")]
    [Tooltip("ON: ダッシュ（スプリント）中に攻撃するとダッシュ攻撃（突き）になる。")]
    [SerializeField] bool enableDashAttack = true;

    [Tooltip("ダッシュ攻撃のダメージ倍率。1.5 なら通常の 1.5 倍。")]
    [SerializeField, Min(0.1f)] float dashAttackDamageMultiplier = 1.5f;

    [Tooltip("ダッシュ攻撃のダウンポイント倍率。0 以下ならダメージ倍率と同じ値を使う。")]
    [SerializeField, Min(0f)] float dashAttackDownPointMultiplier = 0f;

    [Tooltip("踏み込み距離の倍率。SimplePlayerController の attackAssistMicroLungeMeters に掛かる。")]
    [SerializeField, Min(0f)] float dashAttackLungeDistanceScale = 2.6f;

    [Tooltip("ダッシュ攻撃後のクールダウン（秒）。踏ん張りの硬直ぶん長めにする。")]
    [SerializeField, Min(0f)] float dashAttackCooldownSeconds = 0.6f;

    [Tooltip("ダッシュ攻撃中、コンボ入力を受け付けない最低ロック時間（秒）。踏ん張りの硬直。")]
    [SerializeField, Min(0f)] float dashAttackMinLockSeconds = 0.72f;

    [Tooltip("ON: ダッシュ攻撃を出したらダッシュ状態を解除する（Shift を離して押し直すまで再ダッシュ不可）。")]
    [SerializeField] bool dashAttackCancelsSprint = true;

    [Tooltip("ON: ダッシュ攻撃は通常攻撃より多くスタミナを消費する（PlayerLocomotionStamina の dashAttackStaminaCost）。")]
    [SerializeField] bool dashAttackUsesHeavyStaminaCost = true;

    [Header("ダッシュ攻撃のアニメーション")]
    [Tooltip("突きのトリガー名。PlayerAnimator の DashAttack。")]
    [SerializeField] string dashAttackTriggerName = "DashAttack";
    [Tooltip("突きのステート名。PlayerAnimator の DashThrust。")]
    [SerializeField] string dashAttackStateName = "DashThrust";
    [Tooltip("素手・ナックルのダッシュ攻撃のトリガー名。右上から左下へ振り抜く殴り（hero_dashPunch）。\n"
        + "空なら剣と同じ突きを使う。")]
    [SerializeField] string unarmedDashAttackTriggerName = "DashPunch";
    [Tooltip("素手・ナックルのダッシュ攻撃のステート名。PlayerAnimator の DashPunch。")]
    [SerializeField] string unarmedDashAttackStateName = "DashPunch";

    [Header("ダッシュ攻撃の足元エフェクト（砂埃）")]
    [Tooltip("ON: 踏み込み中、足元に地面の材質に応じた砂埃を連続で出す。")]
    [SerializeField] bool spawnDashAttackGroundDust = true;
    [Tooltip("砂埃を出し始める／出し終える正規化時間。踏み込みが走っている区間に合わせる。")]
    [SerializeField, Range(0f, 1f)] float dashAttackDustNormMin = 0.08f;
    [SerializeField, Range(0f, 1f)] float dashAttackDustNormMax = 0.34f;
    [Tooltip("砂埃を出す間隔（秒）。短いほど「ずざざー」と尾を引く。")]
    [SerializeField, Min(0.02f)] float dashAttackDustIntervalSeconds = 0.07f;
    [Tooltip("足元判定を前方へずらす距離（m）。踏み込む前足の位置に寄せる。")]
    [SerializeField] float dashAttackDustForwardOffset = 0.3f;
    [Tooltip("砂埃の左右のばらつき（m）。0 で一直線。")]
    [SerializeField, Min(0f)] float dashAttackDustSideJitter = 0.16f;
    [Tooltip("踏み止まる瞬間に出す大きめの一発。")]
    [SerializeField] bool spawnDashAttackPlantBurst = true;
    [Tooltip("その一発を出す正規化時間。")]
    [SerializeField, Range(0f, 1f)] float dashAttackPlantBurstNorm = 0.33f;

    [Header("ダッシュ攻撃のヒット窓（アニメ正規化時間）")]
    [Tooltip("突きが伸び切る区間。36 フレーム中およそ 6〜13 フレーム目。")]
    [SerializeField, Range(0f, 1f)] float dashAttackHitboxNormMin = 0.16f;
    [SerializeField, Range(0f, 1f)] float dashAttackHitboxNormMax = 0.38f;

    /// <summary>いま再生中のスイングがダッシュ攻撃かどうか。</summary>
    public bool IsDashAttackSwing => _dashAttackSwingActive;

    bool _dashAttackSwingActive;
    bool _dashAttackResolvedThisSwing;
    float _dashDustNextAtUnscaled;
    bool _dashPlantBurstDone;
    SimplePlayerController _dashAttackController;
    bool _dashAttackControllerResolved;

    SimplePlayerController DashAttackController
    {
        get
        {
            if (!_dashAttackControllerResolved)
            {
                _dashAttackControllerResolved = true;
                _dashAttackController = this.GetComponentOrNull<SimplePlayerController>()
                    ?? GetComponentInParent<SimplePlayerController>(true);
            }

            return _dashAttackController;
        }
    }

    /// <summary>ダメージに掛ける倍率。ダッシュ攻撃中のみ 1 以外になる。</summary>
    float DashAttackDamageMultiplierNow =>
        !_dashAttackSwingActive ? 1f
        : IsClawRushSwing ? ClawRushDamageMultiplier
        : Mathf.Max(0.1f, dashAttackDamageMultiplier);

    /// <summary>ダウンポイントに掛ける倍率。</summary>
    float DashAttackDownPointMultiplierNow
    {
        get
        {
            if (!_dashAttackSwingActive)
                return 1f;
            if (IsClawRushSwing)
                return ClawRushDownPointMultiplier;

            return dashAttackDownPointMultiplier > 0f
                ? dashAttackDownPointMultiplier
                : Mathf.Max(0.1f, dashAttackDamageMultiplier);
        }
    }

    /// <summary>
    /// この攻撃をダッシュ攻撃にできるか。コンボ 1 段目・接地・スプリント中のときだけ true。
    /// </summary>
    bool EvaluateDashAttackForStage(int comboStageIndex)
    {
        if (!enableDashAttack || npcCompanionMode)
            return false;
        if (comboStageIndex != 0)
            return false;
        if (_debugForceDashAttack)
            return true;
        if (PlayerGameplayGates.DodgeLockActive || PlayerGameplayGates.KnockbackLockActive)
            return false;

        SimplePlayerController controller = DashAttackController;
        if (controller == null || !controller.IsDashingForAttack)
            return false;
        if (!controller.IsGroundedNow)
            return false;
        if (OptionalPlayerCombatBridge.IsPlungeAttackActive)
            return false;

        if (dashAttackUsesHeavyStaminaCost
            && locomotionStamina != null
            && !locomotionStamina.HasStaminaForDashAttackWith(EquippedWeaponKind))
            return false;

        return true;
    }

    /// <summary>スタミナ計算に使う装備武器の種類。未装備（素手）は None。</summary>
    WeaponKind EquippedWeaponKind =>
        _equippedWeaponData != null && _equippedWeaponData.IsWeapon
            ? _equippedWeaponData.weaponKind
            : WeaponKind.None;

    /// <summary>ダッシュ攻撃のヒット窓。</summary>
    void GetDashAttackHitboxNormWindow(out float min, out float max)
    {
        if (_clawRushSwing)
        {
            // ラッシュは窓を 6 つ持つ。ここでは全体の幅だけ返し、個々の窓は TickClawRushWindow が切る
            min = ClawRushTimeline.FirstWindowNorm;
            max = ClawRushTimeline.LastWindowNorm;
            return;
        }

        min = dashAttackHitboxNormMin;
        max = dashAttackHitboxNormMax;
    }

    /// <summary>
    /// 攻撃開始時のスタミナ消費。ダッシュ攻撃は重い消費を使い、
    /// さらに装備武器の種類（杖＝魔法は重い／剣は軽い）で倍率が変わる。
    /// 足りなければ false を返し、呼び出し側がスイング自体を中止する。
    /// </summary>
    bool TrySpendAttackStaminaForSwing(bool dashAttack)
    {
        if (locomotionStamina == null)
            return true;

        WeaponKind weaponKind = EquippedWeaponKind;

        if (dashAttack && dashAttackUsesHeavyStaminaCost)
            return locomotionStamina.TrySpendDashAttack(weaponKind);

        return locomotionStamina.TrySpendAttack(weaponKind);
    }

    /// <summary>ダッシュ攻撃用のトリガー名。</summary>
    bool TryResolveDashAttackTriggerName(int stage, out string triggerName)
    {
        triggerName = null;
        if (!_dashAttackResolvedThisSwing || stage != 0)
            return false;

        // 爪（ナックル）は裂爪ラッシュ、素手は振り抜きの殴り、剣は突き
        if (ShouldUseClawRush() && !string.IsNullOrEmpty(clawRushTriggerName))
        {
            triggerName = clawRushTriggerName;
            return true;
        }

        triggerName = _usingPunchMotions && !string.IsNullOrEmpty(unarmedDashAttackTriggerName)
            ? unarmedDashAttackTriggerName
            : dashAttackTriggerName;
        if (string.IsNullOrEmpty(triggerName))
            return false;
        return true;
    }

    /// <summary>ダッシュ攻撃用のステート名。</summary>
    bool TryResolveDashAttackStateName(int stage, out string stateName)
    {
        stateName = null;
        if (!_dashAttackResolvedThisSwing || stage != 0)
            return false;

        if (ShouldUseClawRush())
        {
            stateName = clawRushStateName;
            return true;
        }

        stateName = _usingPunchMotions && !string.IsNullOrEmpty(unarmedDashAttackStateName)
            ? unarmedDashAttackStateName
            : dashAttackStateName;
        if (string.IsNullOrEmpty(stateName))
            return false;
        return true;
    }

    /// <summary>アニメ名の解決前に呼ぶ。この 1 スイングをダッシュ攻撃として扱うか決める。</summary>
    void MarkDashAttackResolvedForSwing(bool dashAttack) => _dashAttackResolvedThisSwing = dashAttack;

    /// <summary>ダッシュ攻撃中の最低ロック時間。踏ん張りの硬直ぶん通常より長い。</summary>
    float ResolveMinAttackLockSecondsForSwing(bool dashAttack) =>
        dashAttack && dashAttackMinLockSeconds > 0f ? dashAttackMinLockSeconds : minAttackLockSeconds;

    /// <summary>
    /// ダッシュ攻撃の開始処理。踏み込み倍率・クールダウン・ダッシュ解除をまとめて適用する。
    /// NotifyMeleeAttackMotionBegan（＝踏み込み開始）より前に呼ぶこと。
    /// </summary>
    /// <param name="comboStageIndex">
    /// このスイングの段（0=1段目）。呼び出し時点では <c>activeComboStageIndex</c> がまだ
    /// 更新されていないので、引数で受け取ること。
    /// </param>
    void BeginDashAttackSwing(bool dashAttack, int comboStageIndex)
    {
        _dashAttackSwingActive = dashAttack;
        _dashAttackResolvedThisSwing = dashAttack;
        if (!dashAttack)
            EndClawRush();
        _dashPlantBurstDone = false;
        _dashDustNextAtUnscaled = 0f;
        ResetStepDustForSwing();

        SimplePlayerController controller = DashAttackController;
        if (controller == null)
            return;

        if (dashAttack)
        {
            controller.SetNextAttackLungeDistanceScale(Mathf.Max(0f, dashAttackLungeDistanceScale));
            controller.SetNextAttackLungeDurationScale(1f);
            controller.SetNextAttackLungeAccelerationScale(1f);
        }
        else
        {
            // 通常攻撃は段別。1・2段目は小さく速く、3段目は大きく踏み込む。
            // 段別テーブルが無い場合は従来どおり等倍。
            ImpactStage stage = ResolveImpactStage(comboStageIndex);
            controller.SetNextAttackLungeDistanceScale((stage != null ? stage.lungeDistanceScale : 1f) * ResolveWeaponStageLungeScale(comboStageIndex));
            controller.SetNextAttackLungeDurationScale((stage != null ? stage.lungeDurationScale : 1f) * ResolveWeaponStageLungeDurationScale(comboStageIndex));
            controller.SetNextAttackLungeAccelerationScale(ResolveWeaponStageLungeAccelScale(comboStageIndex));
        }

        if (!dashAttack)
            return;

        // 通常攻撃と同じく、絶対秒のクールダウンをアニメ速度で割る。
        if (dashAttackCooldownSeconds > 0f)
            cooldownTimer = dashAttackCooldownSeconds / ResolveActiveAttackAnimSpeed();

        if (dashAttackCancelsSprint)
            controller.CancelLocomotionBoostForDashAttack();

        // 爪なら滑りと硬直を上書き（裂爪ラッシュ）
        BeginClawRushIfNeeded(true);
    }

    /// <summary>攻撃モーション終了時にダッシュ攻撃フラグを落とす。</summary>
    void EndDashAttackSwing()
    {
        _dashAttackSwingActive = false;
        _dashAttackResolvedThisSwing = false;
        EndClawRush();
    }

    // ───────────────────────────────────────────────────
    //  足元の砂埃（地面の材質に追従。落下攻撃の着地と同じ仕組みに乗せる）
    // ───────────────────────────────────────────────────

    /// <summary>踏み込み中に足元へ砂埃を撒く。Update から毎フレーム呼ぶ。</summary>
    void TickDashAttackGroundDust()
    {
        if (!_dashAttackSwingActive || !spawnDashAttackGroundDust)
            return;

        float n = GetActiveStageNormalizedTimeForHitbox();
        if (n < 0f)
            return;

        if (spawnDashAttackPlantBurst && !_dashPlantBurstDone && n >= dashAttackPlantBurstNorm)
        {
            _dashPlantBurstDone = true;
            TrySpawnGroundDustAt(dashAttackDustForwardOffset, 0f, SurfaceImpactStrength.Heavy);
        }

        if (n < dashAttackDustNormMin || n > dashAttackDustNormMax)
            return;

        if (Time.unscaledTime < _dashDustNextAtUnscaled)
            return;

        _dashDustNextAtUnscaled = Time.unscaledTime + Mathf.Max(0.02f, dashAttackDustIntervalSeconds);
        float side = dashAttackDustSideJitter > 0f
            ? Random.Range(-dashAttackDustSideJitter, dashAttackDustSideJitter)
            : 0f;
        TrySpawnGroundDustAt(dashAttackDustForwardOffset, side, SurfaceImpactStrength.Normal);
    }

    /// <summary>足元の地面を拾って、その材質のエフェクトと SE を鳴らす。</summary>
    void TrySpawnGroundDustAt(float forwardOffset, float sideOffset, SurfaceImpactStrength strength)
    {
        Vector3 foot = transform.position
                     + transform.forward * forwardOffset
                     + transform.right * sideOffset;
        Vector3 origin = foot + Vector3.up * 0.6f;

        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit ground, 2.5f, ~0, QueryTriggerInteraction.Ignore))
            return;

        SurfaceImpactSystem.TryPlayAtHit(ground, strength, transform.root);
    }
}
