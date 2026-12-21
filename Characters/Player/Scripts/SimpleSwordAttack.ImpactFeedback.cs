using UnityEngine;

/// <summary>
/// 通常攻撃を「当てた瞬間」の演出を段別に出し分ける。
///
/// 本体（SimpleSwordAttack.cs）は元々、ヒットストップが二値（通常 / フィニッシャー）で
/// カメラは一度も呼ばれず、段による差が「3段目かどうか」しか無かった。
/// ここで 1段=軽 / 2段=中 / 3段=重 の3段階に割り、時間停止・カメラ・インパクトVFXを揃える。
///
/// 呼び出し元は <c>PlayMeleeHitFeedback()</c>（SimpleSwordAttack.cs）。
/// </summary>
public partial class SimpleSwordAttack
{
    [System.Serializable]
    public sealed class ImpactStage
    {
        [Tooltip("表示用ラベル。挙動には影響しない。")]
        public string label = "1段目";

        [Header("ヒットストップ")]
        [Tooltip("止める時間（実時間・秒）。撃破の 0.14 秒を超えないこと。超えると撃破の格が落ちる。")]
        [Min(0f)] public float hitStopSeconds = 0.045f;

        [Tooltip("止めている間の timeScale。小さいほど完全に止まる。")]
        [Range(0.01f, 1f)] public float hitStopTimeScale = 0.15f;

        [Header("カメラ（ノイズ）")]
        [Tooltip("揺れ幅（m）。0 で揺らさない。")]
        [Min(0f)] public float shakeAmplitude = 0.06f;

        [Tooltip("揺れる時間（秒）。")]
        [Min(0f)] public float shakeSeconds = 0.10f;

        [Tooltip("揺れの回転量（度）。")]
        [Min(0f)] public float shakeRotationDegrees = 0.25f;

        [Tooltip("揺れの周波数（Hz）。")]
        [Min(1f)] public float shakeFrequency = 26f;

        [Header("カメラ（方向つき）")]
        [Tooltip("敵の方向へカメラを突き飛ばす距離（m）。0 で無効。"
            + " 1・2段目で入れると連打時に画面が流れて酔うので、3段目だけに使う。")]
        [Min(0f)] public float kickDistance;

        [Tooltip("突き飛ばしから戻るまでの時間（秒）。")]
        [Min(0f)] public float kickSeconds = 0.18f;

        [Header("インパクトVFX")]
        [Tooltip("ヒット地点に出すエフェクト。血しぶきとは別に重ねる層。")]
        public GameObject impactVfxPrefab;

        [Tooltip("エフェクトのスケール倍率。")]
        [Min(0.01f)] public float impactVfxScale = 1f;

        [Tooltip("エフェクトを破棄するまでの秒数。")]
        [Min(0.05f)] public float impactVfxLifetimeSeconds = 1.2f;

        [Header("振りの軌跡（当たらなくても出る）")]
        [Tooltip("刃が空間に描く弧。ヒットの有無に関係なく振り始めに出る。")]
        public GameObject swingVfxPrefab;

        [Tooltip("軌跡のスケール倍率。")]
        [Min(0.01f)] public float swingVfxScale = 1f;

        [Tooltip("軌跡の回転オフセット（度）。Z を 180 にすると弧が反転する＝返す刃。")]
        public Vector3 swingVfxEulerOffset;

        [Tooltip("軌跡を破棄するまでの秒数。")]
        [Min(0.05f)] public float swingVfxLifetimeSeconds = 0.9f;

        [Header("踏み込み（実際に前へ出る距離）")]
        [Tooltip("踏み込み距離の倍率。基準は SimplePlayerController の attackAssistMicroLungeMeters。"
            + " 3段目を大きくすると『溜めて出す』になる。")]
        [Min(0f)] public float lungeDistanceScale = 1f;

        [Tooltip("踏み込み時間の倍率。小さいほど速く踏み込む。"
            + " 距離だけ伸ばして時間をそのままにすると『滑る』ので、ここも一緒に詰める。")]
        [Range(0.1f, 4f)] public float lungeDurationScale = 1f;

        [Header("踏み込みの土埃（当たらなくても出る）")]
        [Tooltip("踏み込んだ足元に、地面の材質に応じた埃を1回出す。"
            + " ヒットの有無に関係なく出るので、空振りでも『自分が動いた』ことが画面に残る。")]
        public bool stepDust;

        [Tooltip("埃を出す正規化時間。踏み込みが乗り切ったあたりに合わせる。")]
        [Range(0f, 1f)] public float stepDustNormalizedTime = 0.22f;

        [Tooltip("足元からの前方オフセット（m）。踏み出した先に出す。")]
        public float stepDustForwardOffset = 0.35f;

        [Tooltip("ON で Heavy（粒が多い方）を使う。3段目だけ ON が目安。")]
        public bool stepDustHeavy;

        [Header("振りのカメラ（当たらなくても揺れる）")]
        [Tooltip("振ったときの揺れ幅（m）。ヒット時の揺れよりずっと小さくする。0 で無効。")]
        [Min(0f)] public float swingShakeAmplitude = 0.025f;

        [Tooltip("振ったときの揺れの秒数。")]
        [Min(0f)] public float swingShakeSeconds = 0.09f;

        [Tooltip("振ったときの揺れの回転量（度）。")]
        [Min(0f)] public float swingShakeRotationDegrees = 0.18f;
    }

    [Header("当てた瞬間の演出（段別）")]
    [Tooltip("段別の演出を使う。OFF にすると従来どおり二値（通常 / フィニッシャー）に戻る。")]
    [SerializeField] bool useStagedImpactFeedback = true;

    [Tooltip("要素0が1段目、1が2段目、2が3段目。3要素未満だと段別処理は無効になる。")]
    [SerializeField]
    ImpactStage[] impactStages =
    {
        new ImpactStage
        {
            label = "1段目（軽）",
            hitStopSeconds = 0.045f, hitStopTimeScale = 0.15f,
            shakeAmplitude = 0.06f, shakeSeconds = 0.10f, shakeRotationDegrees = 0.25f, shakeFrequency = 26f,
            kickDistance = 0f, kickSeconds = 0.18f,
            impactVfxScale = 0.7f, impactVfxLifetimeSeconds = 1.0f,
        },
        new ImpactStage
        {
            label = "2段目（中）",
            hitStopSeconds = 0.060f, hitStopTimeScale = 0.12f,
            shakeAmplitude = 0.09f, shakeSeconds = 0.13f, shakeRotationDegrees = 0.40f, shakeFrequency = 26f,
            kickDistance = 0f, kickSeconds = 0.18f,
            impactVfxScale = 0.9f, impactVfxLifetimeSeconds = 1.0f,
        },
        new ImpactStage
        {
            label = "3段目（重・フィニッシャー）",
            hitStopSeconds = 0.110f, hitStopTimeScale = 0.06f,
            shakeAmplitude = 0.16f, shakeSeconds = 0.22f, shakeRotationDegrees = 0.90f, shakeFrequency = 22f,
            kickDistance = 0.14f, kickSeconds = 0.18f,
            impactVfxScale = 1.3f, impactVfxLifetimeSeconds = 1.4f,
        },
    };

    /// <summary>
    /// 直前に <see cref="ResolveStageHitStop"/> が決めた timeScale。負なら従来の
    /// <c>hitStopTimeScale</c> を使う。CoHitStop から読まれる。
    /// </summary>
    float _stageHitStopTimeScale = -1f;

    /// <summary>
    /// 近接ヒット点の基準にする「実際に振っている位置」。
    ///
    /// これを <c>transform.position</c>（＝プレイヤーの足元）にしていると、
    /// <c>Collider.ClosestPoint()</c> が相手コライダーの底面を返すので
    /// **ヒットエフェクト・血しぶき・ダメージ数字が全部地面に出る**。
    /// 剣のヒットボックスがあればその中心、無ければ範囲判定ボックスの中心を使う。
    /// </summary>
    Vector3 ResolveMeleeHitOriginWorld()
    {
        if (swordHitbox != null)
        {
            return swordHitbox.bounds.center;
        }

        ResolveMeleeBoxShape(out Vector3 center, out _, out _);
        return center;
    }

    /// <summary>相手コライダー上のヒット点。基準は <see cref="ResolveMeleeHitOriginWorld"/>。</summary>
    Vector3 ResolveMeleeHitPoint(Collider other)
    {
        return DamageHitContext.ResolveHitPoint(other, ResolveMeleeHitOriginWorld());
    }

    ImpactStage ResolveImpactStage(int comboStageIndex)
    {
        if (!useStagedImpactFeedback || impactStages == null || impactStages.Length < 3)
        {
            return null;
        }

        int index = Mathf.Clamp(comboStageIndex, 0, impactStages.Length - 1);
        return impactStages[index];
    }

    /// <summary>
    /// 段に応じたヒットストップ長を返し、timeScale をこのフレームぶん予約する。
    /// 段別が無効なら従来どおりの値を返す。
    /// </summary>
    float ResolveStageHitStop(int comboStageIndex)
    {
        ImpactStage stage = ResolveImpactStage(comboStageIndex);
        if (stage == null)
        {
            _stageHitStopTimeScale = -1f;
            return comboStageIndex >= 2 ? finisherHitStopDurationUnscaled : hitStopDurationUnscaled;
        }

        _stageHitStopTimeScale = stage.hitStopTimeScale;
        return stage.hitStopSeconds;
    }

    /// <summary>
    /// 段に応じてカメラを揺らす。GameplayCameraShake は unscaledDeltaTime 駆動なので
    /// ヒットストップで時間が止まっている最中も揺れる（止まった画面が震える＝手応え）。
    /// </summary>
    void PlayStageImpactCamera(int comboStageIndex, Vector3 hitPoint)
    {
        if (npcCompanionMode)
        {
            return;
        }

        ImpactStage stage = ResolveImpactStage(comboStageIndex);
        if (stage == null)
        {
            return;
        }

        if (stage.shakeAmplitude > 0f && stage.shakeSeconds > 0f)
        {
            GameplayCameraShake.Impulse(
                stage.shakeAmplitude,
                stage.shakeSeconds,
                stage.shakeFrequency,
                stage.shakeRotationDegrees);
        }

        if (stage.kickDistance > 0f && stage.kickSeconds > 0f)
        {
            Vector3 dir = hitPoint - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f)
            {
                dir = transform.forward;
            }

            GameplayCameraShake.Kick(dir.normalized, stage.kickDistance, stage.kickSeconds);
        }
    }

    /// <summary>
    /// 振りの軌跡とカメラ。**ヒットの有無に関係なく振り始めに呼ぶ。**
    ///
    /// 空振りしたときに何も起きないのが「安っぽい」の主因なので、
    /// 当たらなくても「刃が空間を切った」ことだけは画面に残す。
    ///
    /// 生成位置は <see cref="ResolveMeleeHitOriginWorld"/>（胸の高さ）。
    /// 本体の <c>SpawnSwingVfx</c> は <c>swordHitbox</c> 未設定時に
    /// プレイヤーのルート＝**足元**へ出していたので、ここでは使わない。
    /// </summary>
    /// <returns>段別の軌跡を出したら true（本体側の従来処理をスキップする）。</returns>
    bool TryPlayStageSwing(int comboStageIndex)
    {
        ImpactStage stage = ResolveImpactStage(comboStageIndex);
        if (stage == null)
        {
            return false;
        }

        // カメラは VFX が無くても振る。
        if (!npcCompanionMode && stage.swingShakeAmplitude > 0f && stage.swingShakeSeconds > 0f)
        {
            GameplayCameraShake.Impulse(
                stage.swingShakeAmplitude,
                stage.swingShakeSeconds,
                34f,
                stage.swingShakeRotationDegrees);
        }

        // 武器を持っているときは刃のリボンが軌道を描くので、決まった形の弧は出さない。
        // 素手はリボンが無いので今までどおり弧を出す。
        if (suppressSwingArcForWeapons && !_usingPunchMotions)
        {
            return true;
        }

        if (stage.swingVfxPrefab == null)
        {
            return false;
        }

        Vector3 flatForward = transform.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f)
        {
            flatForward = Vector3.forward;
        }

        flatForward.Normalize();

        Vector3 pos = ResolveMeleeHitOriginWorld();
        Quaternion rot = Quaternion.LookRotation(flatForward, Vector3.up)
            * Quaternion.Euler(stage.swingVfxEulerOffset);

        GameObject vfx = VfxPrefabUtility.Instantiate(stage.swingVfxPrefab, pos, rot);
        if (vfx == null)
        {
            return false;
        }

        // 親付けしない。刃が通った跡は空間に残ってほしいので、
        // ランジでプレイヤーが前へ出ても弧は動かさない。
        // 流れが伸びているほど弧を大きくする。数字の伸びが武器の絵にも出る。
        float flowScale = ResolveFlowSwingScale();
        float appliedScale = Mathf.Max(0.01f, stage.swingVfxScale) * flowScale;
        if (!Mathf.Approximately(appliedScale, 1f))
        {
            vfx.transform.localScale *= appliedScale;
        }

        if (tintSwingVfxAtFlowStage3 && ComboFlowState.Stage >= 3)
        {
            // 段3は従来の金。段4以上は流れの色をそのまま弧に乗せる。
            int tintStage = ComboFlowState.Stage;
            TintParticles(vfx, tintStage >= 4 ? ComboFlowPalette.Resolve(tintStage) : flowStage3SwingColor);
        }

        Destroy(vfx, Mathf.Max(0.05f, stage.swingVfxLifetimeSeconds));
        return true;
    }

    /// <summary>流れの段による振りの弧の倍率。</summary>
    float ResolveFlowSwingScale()
    {
        if (!scaleSwingVfxWithFlow)
        {
            return 1f;
        }

        int flowStage = ComboFlowState.Stage;
        if (flowStage >= 3)
        {
            return flowStage3SwingScale;
        }

        return flowStage == 2 ? flowStage2SwingScale : 1f;
    }

    /// <summary>パーティクルの色をまとめて置き換える。段3の金色用。</summary>
    static void TintParticles(GameObject instance, Color color)
    {
        if (instance == null)
        {
            return;
        }

        foreach (ParticleSystem ps in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = ps.main;
            main.startColor = new ParticleSystem.MinMaxGradient(color);
        }
    }

    bool _stepDustDoneThisSwing;

    [Header("素手の3段目（跳んで落ちる）")]
    [Tooltip("素手の3段目だけ、土埃を『踏み切り』と『着地』の2回に分ける。"
        + " あのクリップは跳んでから落ちて殴るので、踏み込みの1回では絵と合わない。")]
    [SerializeField] bool unarmedFinisherJumpDust = true;

    [Tooltip("踏み切りでも土埃を出すか。OFF なら着地の1回だけ。跳び始めに出ると『殴り始めに埃が出る』ように見える。")]
    [SerializeField] bool unarmedFinisherTakeoffDust;

    [Tooltip("踏み切りの土埃を出す正規化時間。上の ON のときだけ使う。")]
    [SerializeField, Range(0f, 1f)] float unarmedFinisherTakeoffDustNorm = 0.10f;

    [Tooltip("着地の土埃を出す正規化時間。クリップでは f14/19 = 0.74 で沈む。")]
    [SerializeField, Range(0f, 1f)] float unarmedFinisherLandingDustNorm = 0.74f;

    [Tooltip("着地の揺れ幅（m）。0 で無効。")]
    [SerializeField, Min(0f)] float unarmedFinisherLandingShake = 0.07f;

    [Tooltip("着地の揺れの秒数。")]
    [SerializeField, Min(0f)] float unarmedFinisherLandingShakeSeconds = 0.12f;

    [Tooltip("着地に重ねる衝撃波。空なら土埃だけ。ボスの着地VFXを小さくして使うのが手軽。")]
    [SerializeField] GameObject unarmedFinisherLandingVfx;

    [Tooltip("衝撃波の大きさ。ボスのVFXをそのまま出すと画面が埋まる。")]
    [SerializeField, Min(0.01f)] float unarmedFinisherLandingVfxScale = 0.3f;

    [Tooltip("衝撃波を消すまでの秒数。")]
    [SerializeField, Min(0.05f)] float unarmedFinisherLandingVfxSeconds = 1.3f;

    [Tooltip("武器を持っているとき、振り出しの弧VFXを出さない。刃のリボンと二重になるため。")]
    [SerializeField] bool suppressSwingArcForWeapons = true;

    [Header("流れ（コンボ）に応じた軌跡")]
    [Tooltip("流れの段が上がるほど振りの弧を大きくする。伸び倍率が上がっていることが武器側にも出る。")]
    [SerializeField] bool scaleSwingVfxWithFlow = true;

    [SerializeField, Range(1f, 2f)] float flowStage2SwingScale = 1.08f;
    [SerializeField, Range(1f, 2f)] float flowStage3SwingScale = 1.22f;

    [Tooltip("段3のあいだ、振りの弧を金に寄せる。段4以上は ComboFlowPalette の色になる。")]
    [SerializeField] bool tintSwingVfxAtFlowStage3 = true;
    [SerializeField] Color flowStage3SwingColor = new(1f, 0.82f, 0.35f, 1f);

    bool _unarmedLandingDustDone;

    /// <summary>スイング開始時に呼ぶ。踏み込み土埃を1スイング1回に戻す。</summary>
    void ResetStepDustForSwing()
    {
        _stepDustDoneThisSwing = false;
        _unarmedLandingDustDone = false;
    }

    /// <summary>
    /// 踏み込んだ足元に材質別の土埃を1回だけ出す。Update から毎フレーム呼ぶ。
    ///
    /// **ヒットの有無を見ない。** 空振りしたときこそ、1.4〜2.5m 前へ出ている事実が
    /// 画面に何も残らない（軌跡と音しか無い）ので、その穴を埋めるのが目的。
    /// ダッシュ攻撃の <see cref="TickDashAttackGroundDust"/> と同じ経路に乗せている。
    /// </summary>
    void TickNormalAttackStepDust()
    {
        if (_dashAttackSwingActive || npcCompanionMode)
        {
            return;
        }

        if (!AttackMotionActiveNow)
        {
            return;
        }

        ImpactStage stage = ResolveImpactStage(ActiveComboStageIndex);
        if (stage == null || !stage.stepDust || IsWeaponStageStepDustDisabled(ActiveComboStageIndex))
        {
            return;
        }

        float n = GetActiveStageNormalizedTimeForHitbox();
        if (n < 0f)
        {
            return;
        }

        // 素手の3段目は跳ぶので、踏み込み1回ではなく踏み切りと着地の2回に分ける。
        bool unarmedJump = unarmedFinisherJumpDust && _usingPunchMotions && ActiveComboStageIndex >= 2;

        // 跳ぶクリップでは踏み切りの埃を既定で出さない。出すと「殴り始めに埃」に見える。
        bool skipFirstDust = unarmedJump && !unarmedFinisherTakeoffDust;
        if (!_stepDustDoneThisSwing && !skipFirstDust)
        {
            float firstNorm = unarmedJump ? unarmedFinisherTakeoffDustNorm : stage.stepDustNormalizedTime;
            if (n >= firstNorm)
            {
                _stepDustDoneThisSwing = true;
                TrySpawnGroundDustAt(
                    unarmedJump ? 0f : stage.stepDustForwardOffset,
                    0f,
                    !unarmedJump && stage.stepDustHeavy
                        ? SurfaceImpactStrength.Heavy
                        : SurfaceImpactStrength.Normal);
            }
        }

        if (unarmedJump && !_unarmedLandingDustDone && n >= unarmedFinisherLandingDustNorm)
        {
            // 着地。踏み切りより重い埃を、踏み出した先へ。
            _unarmedLandingDustDone = true;
            TrySpawnGroundDustAt(stage.stepDustForwardOffset, 0f, SurfaceImpactStrength.Heavy);

            if (unarmedFinisherLandingVfx != null)
            {
                Vector3 landingPos = transform.position + transform.forward * stage.stepDustForwardOffset;
                GameObject wave = VfxPrefabUtility.Instantiate(
                    unarmedFinisherLandingVfx, landingPos, Quaternion.identity);
                if (wave != null)
                {
                    wave.transform.localScale *= Mathf.Max(0.01f, unarmedFinisherLandingVfxScale);
                    // ボスの着地VFXは土煙・破片が Local スケールなので、親を縮めても小さくならない
                    // （ボスと同じ 2.6〜3m の煙が 60 粒以上、画面を埋めていた）。衝撃波・閃光も loop のままなので
                    // 1.3 秒のあいだ何度も広がり直す。ここで一度きり・親のスケールに従う形に直す。
                    foreach (ParticleSystem ps in wave.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        ParticleSystem.MainModule main = ps.main;
                        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                        main.loop = false;
                    }
                    Destroy(wave, Mathf.Max(0.05f, unarmedFinisherLandingVfxSeconds));
                }
            }

            if (unarmedFinisherLandingShake > 0f && unarmedFinisherLandingShakeSeconds > 0f)
            {
                GameplayCameraShake.Impulse(
                    unarmedFinisherLandingShake,
                    unarmedFinisherLandingShakeSeconds,
                    30f,
                    0.35f);
            }
        }
    }

    /// <summary>血しぶきとは別に、段別のインパクトVFXをヒット地点へ重ねる。</summary>
    void SpawnStageImpactVfx(int comboStageIndex, Vector3 hitPoint, Transform victim = null, bool pointResolved = false)
    {
        ImpactStage stage = ResolveImpactStage(comboStageIndex);
        if (stage == null || stage.impactVfxPrefab == null)
        {
            return;
        }

        // 2026-10-03: 刃や拳が触れた点ではなく「敵の体の、こちらを向いた面」に出す（ゼンゼロ式）。
        if (!pointResolved)
            hitPoint = ResolveImpactVfxPoint(hitPoint, victim, impactVfxInset01);

        Vector3 slashDir = ResolveSlashDirection(hitPoint);
        Quaternion rotation = slashDir.sqrMagnitude > 1e-6f
            ? Quaternion.LookRotation(slashDir, Vector3.up)
            : Quaternion.identity;

        GameObject effect = VfxPrefabUtility.Instantiate(stage.impactVfxPrefab, hitPoint, rotation);
        if (effect == null)
        {
            return;
        }
        VfxFollowTarget.Attach(effect, victim);   // 相手と一緒に動く（踏み込みで前へ出るプレイヤーの体と重ならない）

        if (stage.impactVfxScale > 0f && !Mathf.Approximately(stage.impactVfxScale, 1f))
        {
            effect.transform.localScale *= stage.impactVfxScale;
        }

        if (stage.impactVfxLifetimeSeconds > 0f)
        {
            Destroy(effect, stage.impactVfxLifetimeSeconds);
        }

        // 属性が乗った一撃は、ヒットエフェクトを属性の色に染め、属性の当たりの演出を足す（2026-10-12）
        if (_hitElements != ElementMask.None)
            ElementHitVfx.DressWeaponHit(effect, _hitElements, hitPoint, slashDir, comboStageIndex >= 2);
    }

    [Header("ヒットエフェクトの出る位置（2026-10-03）")]
    [Tooltip("ON: ヒットエフェクトを『敵の体の、攻撃した側を向いた面』に出す。\n"
        + "刃や拳が触れた点そのままだと、腕の伸び方で毎回ばらつき、プレイヤーの近くや体の端に出て分かりにくい。")]
    [SerializeField] bool impactVfxOnVictimSurface = true;
    [Tooltip("エフェクトの高さを、敵の体の高さのこの範囲（足元 0 〜 頭 1）に収める。")]
    [SerializeField] Vector2 impactVfxHeightRange01 = new Vector2(0.35f, 0.75f);
    [Tooltip("ヒットエフェクトを、敵の体の表面から中心へこの割合だけ入れた所に出す（0 = 表面）。\n"
        + "表面ちょうどだと、当てたあとも踏み込みで前へ出るプレイヤーの体（頭）と重なって、プレイヤーから出ているように見えた（2026-10-11）")]
    [SerializeField, Range(0f, 0.8f)] float impactVfxInset01 = 0.4f;
    [Tooltip("ヒットエフェクト・血しぶきは、プレイヤーの中心から（水平に）少なくともこの距離だけ離す（m）。\n"
        + "武器ごとの踏み込みや当たり判定の大きさに関係なく、プレイヤーの体から出て見えないようにする安全装置（2026-10-11）")]
    [SerializeField, Min(0f)] float impactVfxMinDistanceFromAttacker = 0.9f;

    /// <summary>
    /// ヒットエフェクトを出す点。敵の体（CharacterController、無ければ当たり判定の合計）の表面のうち、
    /// プレイヤーの方を向いた点。高さは触れた点の高さを、敵の体の 35〜75% に収めたもの。
    /// </summary>
    Vector3 ResolveImpactVfxPoint(Vector3 hitPoint, Transform victim, float inset01 = 0f)
    {
        if (!impactVfxOnVictimSurface || victim == null)
            return KeepAwayFromAttacker(hitPoint, victim != null ? victim.position : hitPoint);

        Collider body = null;
        Bounds bounds = default;
        bool hasBounds = false;
        if (victim.TryGetComponent(out CharacterController cc) && cc.enabled)
        {
            body = cc;
            bounds = cc.bounds;
            hasBounds = true;
        }
        else
        {
            foreach (Collider c in victim.GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.enabled)
                    continue;
                if (!hasBounds) { bounds = c.bounds; hasBounds = true; body = c; }
                else bounds.Encapsulate(c.bounds);
                if (!c.isTrigger && (body == null || body.isTrigger))
                    body = c;
            }
        }
        if (!hasBounds)
            return KeepAwayFromAttacker(hitPoint, victim.position);

        float y = Mathf.Lerp(bounds.min.y, bounds.max.y, impactVfxHeightRange01.x);
        float yMax = Mathf.Lerp(bounds.min.y, bounds.max.y, impactVfxHeightRange01.y);
        y = Mathf.Clamp(hitPoint.y, y, yMax);

        Vector3 attacker = transform.position;
        attacker.y = y;
        Vector3 center = bounds.center;
        center.y = y;

        // 敵の体の表面で、プレイヤーに一番近い点（＝こちらを向いた面）
        Vector3 surface = body != null ? body.ClosestPoint(attacker) : center;
        if ((surface - attacker).sqrMagnitude < 1e-4f)
        {
            // プレイヤーが体の中にいる（めり込み）: 中心からプレイヤー方向へ体の半径ぶん
            Vector3 dir = attacker - center;
            dir.y = 0f;
            float r = Mathf.Min(bounds.extents.x, bounds.extents.z);
            surface = center + (dir.sqrMagnitude > 1e-6f ? dir.normalized : -transform.forward) * r;
        }
        // 少し体の中へ入れる（表面ちょうどだと、踏み込みで前へ出たプレイヤーの体と重なる）
        if (inset01 > 0f)
            surface = Vector3.Lerp(surface, center, inset01);
        surface.y = y;
        return KeepAwayFromAttacker(surface, center);
    }

    /// <summary>
    /// エフェクトの出る点を、プレイヤーの中心から水平に impactVfxMinDistanceFromAttacker 以上離す（敵の中心の方へ押す。中心は越えない）。
    /// 新しい武器を作るたびに「ヒットエフェクトがプレイヤーの頭から出る」が起きていた（踏み込みが長い・当たり判定が体に近い武器ほど出る）。
    /// 武器の設定に頼らず、ここで必ず離す（2026-10-11 再発防止）。
    /// </summary>
    Vector3 KeepAwayFromAttacker(Vector3 point, Vector3 victimCenter)
    {
        float minD = impactVfxMinDistanceFromAttacker;
        if (minD <= 0f)
            return point;
        Vector3 attacker = transform.position;
        Vector3 flat = point - attacker;
        flat.y = 0f;
        if (flat.sqrMagnitude >= minD * minD)
            return point;
        Vector3 toCenter = victimCenter - attacker;
        toCenter.y = 0f;
        float dc = toCenter.magnitude;
        Vector3 dir = dc > 1e-4f ? toCenter / dc : (flat.sqrMagnitude > 1e-6f ? flat.normalized : transform.forward);
        float dist = dc > 1e-4f ? Mathf.Min(minD, dc) : minD;
        Vector3 moved = attacker + dir * dist;
        moved.y = point.y;
        return moved;
    }
}
