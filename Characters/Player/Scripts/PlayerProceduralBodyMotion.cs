using System;
using UnityEngine;

/// <summary>
/// アニメーションクリップに一切入っていない「腰の移動」を、実行時にコードで足す。
///
/// 経緯:
///   プレイヤーの .anim は全クリップ・全ボーンで位置カーブが実質ゼロ（最大 0.9mm）で、
///   すべての動きが関節の回転だけでできている。そのため
///     ・走りに上下動が無く氷の上を滑って見える
///     ・攻撃に踏み込みの体重が乗らない
///     ・着地に沈み込みが無い
///   という状態になっている。クリップを作り直さずにこれを埋めるのがこのスクリプト。
///
/// 仕組み:
///   Animator がポーズを書いた後（LateUpdate）に <see cref="spineBone"/> の localPosition を
///   「基準値 + オフセット」で上書きする。加算ではなく毎フレーム代入なので累積しない。
///
///   動かすのは spine（胴の根元）であって torsoControl ではない。
///   ボーン階層は
///       heroArmature / hips.002 / torsoControl / hipsControl / hips / thigh.* ...  ← 脚
///                                             / spine / chest / ...                ← 胴
///   なので torsoControl を動かすと足まで一緒に沈んで地面にめり込む。
///   spine から上だけを動かせば、足は接地したまま上体に重さが出る。
///
/// 実行順:
///   85。ゲームプレイ側（DodgeController 65 / Knockback 70）より後、
///   DrainHoleUpperBodyAim（90、chest を world 回転で上書き）より前。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(85)]
public sealed class PlayerProceduralBodyMotion : MonoBehaviour
{
    [Serializable]
    public sealed class LungeStage
    {
        [Tooltip("表示用ラベル。挙動には影響しない。")]
        public string label = "1段目";

        [Tooltip("前方への踏み込み量（m）。上体が攻撃方向へ出る。")]
        [Min(0f)] public float forward = 0.06f;

        [Tooltip("沈み込み量（m）。腰を落とす。")]
        [Min(0f)] public float sink = 0.015f;

        [Tooltip("前傾角（度）。踏み込みに合わせて上体を倒す。")]
        [Range(0f, 20f)] public float pitchDegrees = 3f;

        [Tooltip("オフセットが最大になる正規化時間。実際に振り切る瞬間に合わせる。")]
        [Range(0f, 1f)] public float peakNormalizedTime = 0.18f;

        [Tooltip("オフセットが0に戻り切る正規化時間。ここより後は何も足さない。")]
        [Range(0f, 1f)] public float returnNormalizedTime = 0.55f;

        [Header("溜め（引く動作）")]
        [Tooltip("打つ前に後ろへ引く量（m）。クリップ側に溜めが0フレームしか無いので、ここで作る。"
            + " 0 で従来どおり『前に出るだけ』。")]
        [Min(0f)] public float windupPullbackMeters = 0.05f;

        [Tooltip("ピーク時間のうち、どこまでを溜めに使うか。0.5 なら前半が引き、後半が打ち抜き。")]
        [Range(0.1f, 0.9f)] public float windupRatio = 0.55f;

        [Header("体幹の捻り（肩を動かす）")]
        [Tooltip("溜めで体を捻る角度（度）。振る側と逆へ捻ってから打ち抜く。"
            + " クリップは spine が全段で0°なので、胴のしなりはここでしか作れない。")]
        [Range(0f, 30f)] public float windupYawDegrees = 7f;

        [Tooltip("打ち抜きで体を捻る角度（度）。溜めと逆向き。")]
        [Range(0f, 30f)] public float strikeYawDegrees = 10f;

        [Tooltip("捻る向き。右手の振りは -1、左手は +1 が自然。")]
        [Range(-1f, 1f)] public float yawSign = -1f;

        [Tooltip("溜めのときに肩を少し上げる量（m）。振りかぶりに見える。")]
        [Range(0f, 0.1f)] public float windupLiftMeters = 0.018f;
    }

    // ---------------------------------------------------------------- 参照

    [Header("参照")]
    [Tooltip("動かすボーン。未設定なら 'spine' を名前で探す。"
        + " torsoControl や hips を指定すると足まで沈むので不可。")]
    [SerializeField] Transform spineBone;

    [Tooltip("未設定なら同じ GameObject 以下から取得する。")]
    [SerializeField] Animator animator;

    [Tooltip("未設定なら同じ GameObject 以下から取得する。")]
    [SerializeField] SimplePlayerController controller;

    [Tooltip("未設定なら同じ GameObject 以下から取得する。")]
    [SerializeField] SimpleSwordAttack melee;

    [Tooltip("前後左右の基準にする向き。未設定ならこの GameObject の transform。")]
    [SerializeField] Transform facingSource;

    // ---------------------------------------------------------------- 走行の上下動

    [Header("待機の呼吸")]
    [Tooltip("待機クリップ（hero_idle）は117フレーム完全に静止していて、立っているだけで石像に見える。"
        + " 止まっている間だけ、胴に小さな上下と反りを足して息をさせる。")]
    [SerializeField] bool enableIdleBreath = true;

    [Tooltip("息の上下量（m）。大きくすると膨らんで見える。")]
    [SerializeField, Min(0f)] float breathMeters = 0.025f;

    [Tooltip("息に合わせた上体の反り（度）。")]
    [SerializeField, Range(0f, 4f)] float breathPitchDegrees = 1.5f;

    [Tooltip("ひと呼吸の秒数。実際の呼吸は4秒前後。")]
    [SerializeField, Min(0.2f)] float breathCycleSeconds = 3.8f;

    [Tooltip("この Speed を超えると呼吸を止める（歩き出したら消す）。")]
    [SerializeField, Min(0.01f)] float breathSpeedFadeOut = 1.2f;

    [Tooltip("呼吸の出入りの速さ。大きいほど素早く切り替わる。")]
    [SerializeField, Min(0.1f)] float breathBlendSpeed = 2.5f;

    [Header("走行・歩行の上下動（bob）")]
    [Tooltip("走行 bob を有効にする。")]
    [SerializeField] bool enableLocomotionBob = true;

    [Tooltip("ロコモーションのブレンドステート名。normalizedTime を足の周期として使う。")]
    [SerializeField] string locomotionStateName = "Idle Walk Run Blend";

    [Tooltip("Animator の速度パラメータ名。振幅の決定に使う。")]
    [SerializeField] string speedParameterName = "Speed";

    [Tooltip("歩き（Speed がこの値のとき）の沈み量（m）。")]
    [SerializeField, Min(0f)] float walkBobMeters = 0.014f;

    [Tooltip("走り（Speed がこの値のとき）の沈み量（m）。")]
    [SerializeField, Min(0f)] float runBobMeters = 0.032f;

    [Tooltip("bob の振幅が歩きぶんになる Speed。")]
    [SerializeField, Min(0.01f)] float walkSpeedReference = 2f;

    [Tooltip("bob の振幅が走りぶんになる Speed。")]
    [SerializeField, Min(0.01f)] float runSpeedReference = 6f;

    [Tooltip("左右の揺れ幅（m）。1歩ごとではなく1サイクルに1回。0 で無効。")]
    [SerializeField, Min(0f)] float lateralSwayMeters = 0.011f;

    [Tooltip("接地サイクルのどこで最も沈むか。hero_run の足音イベント位置に合わせる。")]
    [SerializeField, Range(0f, 1f)] float footContactPhase = 0.234f;

    [Tooltip("走行時の前傾角（度）。速度に比例。")]
    [SerializeField, Range(0f, 15f)] float runLeanDegrees = 3.5f;

    // ---------------------------------------------------------------- 攻撃の踏み込み

    [Header("攻撃の踏み込み")]
    [Tooltip("攻撃の踏み込みを有効にする。")]
    [SerializeField] bool enableAttackLunge = true;

    [Tooltip("剣など武器装備時の段別設定。要素0が1段目。")]
    [SerializeField]
    LungeStage[] armedStages =
    {
        new LungeStage { label = "剣 1段目", forward = 0.060f, sink = 0.015f, pitchDegrees = 3.0f, peakNormalizedTime = 0.16f, returnNormalizedTime = 0.50f },
        new LungeStage { label = "剣 2段目", forward = 0.080f, sink = 0.020f, pitchDegrees = 4.0f, peakNormalizedTime = 0.16f, returnNormalizedTime = 0.50f },
        new LungeStage { label = "剣 3段目", forward = 0.150f, sink = 0.050f, pitchDegrees = 7.5f, peakNormalizedTime = 0.54f, returnNormalizedTime = 0.95f },
    };

    [Tooltip("素手時の段別設定。素手クリップは打撃の瞬間が剣より後ろにある。")]
    [SerializeField]
    LungeStage[] unarmedStages =
    {
        new LungeStage { label = "素手 1段目", forward = 0.050f, sink = 0.012f, pitchDegrees = 2.5f, peakNormalizedTime = 0.34f, returnNormalizedTime = 0.85f },
        new LungeStage { label = "素手 2段目", forward = 0.065f, sink = 0.016f, pitchDegrees = 3.5f, peakNormalizedTime = 0.34f, returnNormalizedTime = 0.85f },
        new LungeStage { label = "素手 3段目", forward = 0.120f, sink = 0.040f, pitchDegrees = 6.5f, peakNormalizedTime = 0.30f, returnNormalizedTime = 0.85f },
    };

    // ---------------------------------------------------------------- 着地

    [Header("着地の沈み込み")]
    [Tooltip("着地の沈み込みを有効にする。")]
    [SerializeField] bool enableLandingCompression = true;

    [Tooltip("この落下速度（m/s）未満の着地では何もしない。")]
    [SerializeField, Min(0f)] float landingMinFallSpeed = 2f;

    [Tooltip("沈み込みが最大になる落下速度（m/s）。")]
    [SerializeField, Min(0.01f)] float landingMaxFallSpeed = 12f;

    [Tooltip("最小の沈み込み量（m）。")]
    [SerializeField, Min(0f)] float landingSinkMinMeters = 0.035f;

    [Tooltip("最大の沈み込み量（m）。")]
    [SerializeField, Min(0f)] float landingSinkMaxMeters = 0.13f;

    [Tooltip("沈み込むまでの時間（秒）。")]
    [SerializeField, Min(0.01f)] float landingSinkSeconds = 0.10f;

    [Tooltip("沈み込みから戻るまでの時間（秒）。")]
    [SerializeField, Min(0.01f)] float landingRiseSeconds = 0.20f;

    [Tooltip("着地時の前傾角（度）。")]
    [SerializeField, Range(0f, 20f)] float landingPitchDegrees = 5f;

    // ---------------------------------------------------------------- 回避

    [Header("回避の踏み切り")]
    [Tooltip("回避の沈み込みを有効にする。")]
    [SerializeField] bool enableDodgeCrouch = true;

    [Tooltip("回避中の沈み込み量（m）。")]
    [SerializeField, Min(0f)] float dodgeSinkMeters = 0.055f;

    [Tooltip("回避の進行方向への傾き（度）。")]
    [SerializeField, Range(0f, 25f)] float dodgeLeanDegrees = 8f;

    [Tooltip("回避開始から沈み切るまでの時間（秒）。")]
    [SerializeField, Min(0.01f)] float dodgeSinkSeconds = 0.07f;

    [Tooltip("回避の残り時間のうち、この割合で戻し始める。")]
    [SerializeField, Range(0.1f, 1f)] float dodgeRecoverFrom = 0.55f;

    [Tooltip("回避の想定継続時間（秒）。PlayerDodgeController の dodgeDurationSeconds に合わせる。")]
    [SerializeField, Min(0.05f)] float dodgeDurationSeconds = 0.32f;

    // ---------------------------------------------------------------- 被弾

    [Header("被弾のリコイル")]
    [Tooltip("被弾リコイルの後退量（m）。ApplyHitRecoil() を外部から呼んだときに使う。")]
    [SerializeField, Min(0f)] float hitRecoilMeters = 0.055f;

    [Tooltip("被弾リコイルの傾き（度）。")]
    [SerializeField, Range(0f, 25f)] float hitRecoilDegrees = 7f;

    [Tooltip("被弾リコイルが戻るまでの時間（秒）。")]
    [SerializeField, Min(0.01f)] float hitRecoilSeconds = 0.16f;

    // ---------------------------------------------------------------- 安全弁

    [Header("安全弁")]
    [Tooltip("上下オフセットの絶対上限（m）。これを超えると足が地面から離れて見える。")]
    [SerializeField, Min(0f)] float maxVerticalMeters = 0.16f;

    [Tooltip("水平オフセットの絶対上限（m）。")]
    [SerializeField, Min(0f)] float maxHorizontalMeters = 0.22f;

    [Tooltip("傾きの絶対上限（度）。")]
    [SerializeField, Range(0f, 45f)] float maxTiltDegrees = 14f;

    [Tooltip("体幹の捻りの絶対上限（度）。大きすぎると腰から千切れて見える。")]
    [SerializeField, Range(0f, 45f)] float maxTwistDegrees = 20f;

    [Tooltip("オフセットの追従の速さ。大きいほど機敏。0 で平滑化なし。")]
    [SerializeField, Min(0f)] float offsetSmoothing = 26f;

    [Header("デバッグ")]
    [Tooltip("全機能を一括で切る。ON/OFF の比較用。")]
    [SerializeField] bool masterEnable = true;

    [Header("曲がる・止まるときの体の傾き（2026-11-11 本人「動きが硬い」）")]
    [Tooltip("ON: 曲がる方へ上体を傾け、走り出しで前へ、止まるときに後ろへ傾ける（見た目だけ）")]
    [SerializeField] bool enableTurnLean = true;
    [Tooltip("向きの変わる速さ 100°/秒あたりの横の傾き（度）")]
    [SerializeField, Range(0f, 10f)] float turnLeanDegreesPer100 = 2.2f;
    [SerializeField, Range(0f, 20f)] float turnLeanMaxDegrees = 9f;
    [Tooltip("前後の加速 10m/秒² あたりの前後の傾き（度）。走り出しで前へ、止まるときに後ろへ")]
    [SerializeField, Range(0f, 10f)] float accelLeanDegreesPer10 = 1.6f;
    [SerializeField, Range(0f, 20f)] float accelLeanMaxDegrees = 5f;
    float _prevYaw, _yawRate, _prevFwdSpeed, _fwdAccel;
    bool _leanInit;
    CharacterController _leanCc;

    // ---------------------------------------------------------------- 内部状態

    Transform _facing;
    Vector3 _spineBaseLocalPosition;
    bool _resolved;

    int _speedParamHash;
    bool _hasSpeedParam;
    int _locomotionStateHash;

    Vector3 _smoothedOffset;
    float _breathPhase;
    float _breathWeight;
    float _smoothedPitch;
    float _smoothedRoll;
    float _smoothedYaw;

    // 着地
    float _landingTimer = -1f;
    float _landingStrength01;
    bool _wasGrounded = true;

    // 回避
    float _dodgeTimer = -1f;
    bool _wasDodging;

    // 被弾
    float _hitRecoilTimer = -1f;
    Vector3 _hitRecoilDirectionWorld;
    float _hitRecoilStrength01;

    void Awake()
    {
        ResolveReferences();
    }

    void OnEnable()
    {
        _smoothedOffset = Vector3.zero;
        _smoothedPitch = 0f;
        _smoothedRoll = 0f;
        _smoothedYaw = 0f;
        _landingTimer = -1f;
        _dodgeTimer = -1f;
        _hitRecoilTimer = -1f;
        _wasGrounded = true;
        _wasDodging = false;
    }

    void ResolveReferences()
    {
        if (_resolved)
        {
            return;
        }

        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>(true);
        }

        if (controller == null)
        {
            controller = GetComponentInChildren<SimplePlayerController>(true);
        }

        if (melee == null)
        {
            melee = GetComponentInChildren<SimpleSwordAttack>(true);
        }

        if (facingSource == null)
        {
            facingSource = transform;
        }

        _facing = facingSource;

        if (spineBone == null)
        {
            spineBone = FindBoneByName("spine");
        }

        if (spineBone != null)
        {
            _spineBaseLocalPosition = spineBone.localPosition;
        }
        else
        {
            Debug.LogWarning(
                $"[{nameof(PlayerProceduralBodyMotion)}] {name}: 'spine' ボーンが見つかりません。無効化します。",
                this);
            enabled = false;
            return;
        }

        if (animator != null)
        {
            _speedParamHash = Animator.StringToHash(speedParameterName);
            _hasSpeedParam = HasParameter(animator, speedParameterName);
            _locomotionStateHash = Animator.StringToHash(locomotionStateName);
        }

        _resolved = true;
    }

    Transform FindBoneByName(string boneName)
    {
        Transform[] all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == boneName)
            {
                return all[i];
            }
        }

        return null;
    }

    static bool HasParameter(Animator target, string parameterName)
    {
        AnimatorControllerParameter[] parameters = target.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name == parameterName)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 被弾のリコイルを開始する。<paramref name="fromWorldDirection"/> は攻撃が飛んできた向き。
    /// </summary>
    int _suppressUntilFrame = -1;

    /// <summary>
    /// このフレームだけ、足し込む動き（呼吸・踏み込み・捻りなど）を全部止める（0 へなめらかに戻す）。
    /// 止めたい間は毎フレーム（Update で）呼ぶ。
    /// 使い所: 刀の居合い。クリップ側に胴のひねりと前傾が入っていて、手が腰の鞘の柄に合わせてある。
    /// ここで胴（spine）だけ動かすと、手は胴と一緒に動き、鞘は腰（hips）に付いているので、手が柄から外れる。
    /// </summary>
    public void SuppressThisFrame() => _suppressUntilFrame = Time.frameCount;

    public void ApplyHitRecoil(Vector3 fromWorldDirection, float strength01 = 1f)
    {
        fromWorldDirection.y = 0f;

        if (fromWorldDirection.sqrMagnitude < 0.0001f)
        {
            fromWorldDirection = -transform.forward;
        }

        _hitRecoilDirectionWorld = fromWorldDirection.normalized;
        _hitRecoilStrength01 = Mathf.Clamp01(strength01);
        _hitRecoilTimer = 0f;
    }

    void LateUpdate()
    {
        if (spineBone == null)
        {
            return;
        }

        if (!masterEnable)
        {
            spineBone.localPosition = _spineBaseLocalPosition;
            return;
        }

        // 起き上がりの演出中は何も足さない（2026-10-21）。
        // 呼吸の上下と前傾は「立っている体」用。倒れている間に足すと、胴ごと上下して手がブルブル震え、
        // 前傾で上体が床へ押されて右手が床に埋まっていた。起床クリップをそのまま見せる。
        if (DungeonWakeUpSequence.IsPlaying)
        {
            spineBone.localPosition = _spineBaseLocalPosition;
            _smoothedOffset = Vector3.zero;
            _smoothedPitch = _smoothedRoll = _smoothedYaw = 0f;
            return;
        }

        float dt = Time.deltaTime;
        float unscaledDt = GameplayWorldPause.DeltaTime;

        TrackLandingEdge(unscaledDt);
        TrackDodgeEdge(unscaledDt);
        TrackHitRecoil(unscaledDt);

        // ローカル空間（キャラの前後左右）でのオフセットを積む
        float forward = 0f;
        float up = 0f;
        float right = 0f;
        float pitch = 0f;
        float roll = 0f;
        float yaw = 0f;

        AccumulateIdleBreath(ref up, ref pitch, dt);
        AccumulateLocomotionBob(ref up, ref right, ref pitch);
        AccumulateAttackLunge(ref forward, ref up, ref pitch, ref yaw);
        AccumulateLanding(ref up, ref pitch);
        AccumulateDodge(ref up, ref pitch);
        AccumulateHitRecoil(ref forward, ref right, ref pitch, ref roll);
        AccumulateTurnLean(ref pitch, ref roll, dt);
        AccumulateDashStep(ref forward, ref up, ref pitch);
        AccumulateSlidePose(ref up, ref pitch);

        if (_suppressUntilFrame >= Time.frameCount)
        {
            forward = up = right = pitch = roll = yaw = 0f;
        }

        Vector3 target = new Vector3(
            Mathf.Clamp(right, -maxHorizontalMeters, maxHorizontalMeters),
            Mathf.Clamp(up, -maxVerticalMeters, maxVerticalMeters),
            Mathf.Clamp(forward, -maxHorizontalMeters, maxHorizontalMeters));

        float targetPitch = Mathf.Clamp(pitch, -maxTiltDegrees, maxTiltDegrees);
        float targetRoll = Mathf.Clamp(roll, -maxTiltDegrees, maxTiltDegrees);
        float targetYaw = Mathf.Clamp(yaw, -maxTwistDegrees, maxTwistDegrees);

        if (offsetSmoothing > 0f)
        {
            float k = 1f - Mathf.Exp(-offsetSmoothing * Mathf.Max(dt, 0.0001f));
            _smoothedOffset = Vector3.Lerp(_smoothedOffset, target, k);
            _smoothedPitch = Mathf.Lerp(_smoothedPitch, targetPitch, k);
            _smoothedRoll = Mathf.Lerp(_smoothedRoll, targetRoll, k);
            _smoothedYaw = Mathf.Lerp(_smoothedYaw, targetYaw, k);
        }
        else
        {
            _smoothedOffset = target;
            _smoothedPitch = targetPitch;
            _smoothedRoll = targetRoll;
            _smoothedYaw = targetYaw;
        }

        ApplyToBone();
    }

    void ApplyToBone()
    {
        Transform facing = _facing != null ? _facing : transform;

        Vector3 worldOffset =
            facing.right * _smoothedOffset.x +
            Vector3.up * _smoothedOffset.y +
            facing.forward * _smoothedOffset.z;

        Transform parent = spineBone.parent;

        // 位置: 加算ではなく「基準 + デルタ」で毎フレーム代入する（累積しない）。
        // spine の位置カーブは全クリップで定数なので基準はキャッシュで足りる。
        // InverseTransformVector はモデルのスケール（0.004）も吸収する。
        Vector3 localDelta = parent != null
            ? parent.InverseTransformVector(worldOffset)
            : worldOffset;

        spineBone.localPosition = _spineBaseLocalPosition + localDelta;

        // 傾き・捻り: Animator が書いた回転の上に world 空間で足す。
        // yaw（上下軸の捻り）が「肩から出る打撃」の正体。クリップ側は spine が全段 0°。
        if (Mathf.Abs(_smoothedPitch) > 0.01f
            || Mathf.Abs(_smoothedRoll) > 0.01f
            || Mathf.Abs(_smoothedYaw) > 0.01f)
        {
            Quaternion tilt =
                Quaternion.AngleAxis(_smoothedYaw, Vector3.up) *
                Quaternion.AngleAxis(_smoothedPitch, facing.right) *
                Quaternion.AngleAxis(_smoothedRoll, facing.forward);
            spineBone.rotation = tilt * spineBone.rotation;
        }
    }


    /// <summary>
    /// 止まっている間だけ息をさせる。
    ///
    /// <para>
    /// <c>hero_idle</c> は 117 フレームすべてで腰も頭も 1mm も動かない完全な静止クリップ。
    /// 待機のたびにキャラが石像になるので、ここで最低限の生命感を足す。
    /// 歩き出したら消す（bob と二重になると揺れすぎる）。
    /// </para>
    /// </summary>
    void AccumulateIdleBreath(ref float up, ref float pitch, float dt)
    {
        if (!enableIdleBreath)
        {
            return;
        }

        float target = 1f;

        if (animator != null && _hasSpeedParam)
        {
            float speed = animator.GetFloat(_speedParamHash);
            target = 1f - Mathf.Clamp01(speed / Mathf.Max(0.01f, breathSpeedFadeOut));
        }

        // 攻撃・回避・被弾の最中は他のオフセットが主役なので譲る。
        if (SimpleSwordAttack.IsAttackMotionActive || PlayerDodgeController.IsDodging)
        {
            target = 0f;
        }

        float k = 1f - Mathf.Exp(-breathBlendSpeed * Mathf.Max(dt, 0.0001f));
        _breathWeight = Mathf.Lerp(_breathWeight, target, k);
        if (_breathWeight <= 0.001f)
        {
            return;
        }

        _breathPhase += dt / Mathf.Max(0.2f, breathCycleSeconds);
        if (_breathPhase > 1f)
        {
            _breathPhase -= 1f;
        }

        // 吸う方をゆっくり、吐く方を少し速く。正弦そのままより生きて見える。
        float s = Mathf.Sin(_breathPhase * Mathf.PI * 2f);
        float shaped = s * (s > 0f ? 1f : 0.8f);

        up += shaped * breathMeters * _breathWeight;
        pitch += -shaped * breathPitchDegrees * _breathWeight;
    }

    // ---------------------------------------------------------------- 各要素

    void AccumulateLocomotionBob(ref float up, ref float right, ref float pitch)
    {
        if (!enableLocomotionBob || animator == null || !_hasSpeedParam)
        {
            return;
        }

        if (controller != null && !controller.IsGroundedNow)
        {
            return;
        }

        if (melee != null && melee.IsMeleeAttackMotionActive)
        {
            return;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        if (state.shortNameHash != _locomotionStateHash && !state.IsName(locomotionStateName))
        {
            return;
        }

        float speed = animator.GetFloat(_speedParamHash);
        if (speed <= 0.05f)
        {
            return;
        }

        // 歩き〜走りで振幅を補間。歩き未満は歩きぶんを線形に絞る。
        float amplitude;
        if (speed <= walkSpeedReference)
        {
            amplitude = Mathf.Lerp(0f, walkBobMeters, speed / Mathf.Max(walkSpeedReference, 0.01f));
        }
        else
        {
            float t = Mathf.InverseLerp(walkSpeedReference, runSpeedReference, speed);
            amplitude = Mathf.Lerp(walkBobMeters, runBobMeters, t);
        }

        float cyclePhase = Mathf.Repeat(state.normalizedTime - footContactPhase, 1f);

        // 1サイクルに2歩。接地の瞬間に最も沈む。
        float bob = -amplitude * 0.5f * (1f + Mathf.Cos(2f * Mathf.PI * (cyclePhase * 2f)));
        up += bob;

        // 左右の揺れは1サイクルに1回。
        if (lateralSwayMeters > 0f)
        {
            float swayScale = amplitude / Mathf.Max(runBobMeters, 0.0001f);
            right += lateralSwayMeters * swayScale * Mathf.Sin(2f * Mathf.PI * cyclePhase);
        }

        // 速度に比例した前傾。
        float leanT = Mathf.InverseLerp(walkSpeedReference, runSpeedReference, speed);
        pitch += runLeanDegrees * leanT;
    }

    [Header("ダッシュの踏み込み（2026-11-11）")]
    [Tooltip("Shift の踏み込みの間、体を前へ倒して少し沈める")]
    public bool enableDashStepPose = true;
    [Tooltip("踏み込みで前へ倒す角度（度）")]
    public float dashStepPitchDegrees = 12f;
    [Tooltip("踏み込みで沈む量（m）")]
    public float dashStepSink = 0.07f;
    SimplePlayerController _stepMove;

    [Header("スライディング（2026-11-11）")]
    [Tooltip("滑っている間、体を後ろへ倒す（滑り専用のアニメが無い間の仮の見た目）")]
    public bool enableSlidePose = true;
    [Tooltip("滑りで後ろへ倒す角度（度）")]
    public float slidePitchDegrees = 28f;
    [Tooltip("滑りで沈む量（m）")]
    public float slideSink = 0.12f;

    void AccumulateSlidePose(ref float up, ref float pitch)
    {
        if (!enableSlidePose) return;
        if (_stepMove == null) _stepMove = GetComponentInParent<SimplePlayerController>();
        if (_stepMove == null) return;
        float e = _stepMove.SlidePose01;
        if (e <= 0f) return;
        e = e * e * (3f - 2f * e);
        pitch -= slidePitchDegrees * e;
        up -= slideSink * e;
    }

    void AccumulateDashStep(ref float forward, ref float up, ref float pitch)
    {
        if (!enableDashStepPose) return;
        if (_stepMove == null) _stepMove = GetComponentInParent<SimplePlayerController>();
        if (_stepMove == null) return;
        float e = _stepMove.DashStep01;
        if (e <= 0f) return;
        // 踏み込んだ瞬間に一番深く、戻りはなめらかに
        pitch += dashStepPitchDegrees * e;
        up -= dashStepSink * e;
        forward += 0.05f * e;
    }

    void AccumulateTurnLean(ref float pitch, ref float roll, float dt)
    {
        if (!enableTurnLean || dt <= 1e-5f) return;
        Transform facing = _facing != null ? _facing : transform;
        if (_leanCc == null) _leanCc = GetComponentInParent<CharacterController>();
        float yawNow = facing.eulerAngles.y;
        Vector3 v = _leanCc != null ? _leanCc.velocity : Vector3.zero; v.y = 0f;
        float fwd = Vector3.Dot(v, facing.forward);
        if (!_leanInit) { _prevYaw = yawNow; _prevFwdSpeed = fwd; _leanInit = true; return; }
        float rate = Mathf.DeltaAngle(_prevYaw, yawNow) / dt;
        float accel = (fwd - _prevFwdSpeed) / dt;
        _prevYaw = yawNow; _prevFwdSpeed = fwd;
        // ばらつきを均す（1 コマの跳ねで体がガクッとしない）
        float k = 1f - Mathf.Exp(-dt * 12f);
        _yawRate = Mathf.Lerp(_yawRate, rate, k);
        _fwdAccel = Mathf.Lerp(_fwdAccel, accel, k);
        bool grounded = _leanCc == null || _leanCc.isGrounded;
        float speed01 = Mathf.Clamp01(v.magnitude / 4f);   // 止まっている時の振り向きでは傾けない
        // 右へ曲がる（yaw が増える）と右へ傾く。facing.forward 軸のロールは正で左へ倒れるので符号を反転
        float r = -Mathf.Clamp(_yawRate / 100f * turnLeanDegreesPer100, -turnLeanMaxDegrees, turnLeanMaxDegrees) * speed01;
        float p = Mathf.Clamp(_fwdAccel / 10f * accelLeanDegreesPer10, -accelLeanMaxDegrees, accelLeanMaxDegrees);
        if (!grounded) { r *= 0.4f; p = 0f; }
        roll += r;
        pitch += p;
    }

    void AccumulateAttackLunge(ref float forward, ref float up, ref float pitch, ref float yaw)
    {
        if (!enableAttackLunge || melee == null || !melee.IsMeleeAttackMotionActive)
        {
            return;
        }

        LungeStage[] table = melee.IsUsingUnarmedPunchAttacks ? unarmedStages : armedStages;
        if (table == null || table.Length == 0)
        {
            return;
        }

        int stageIndex = Mathf.Clamp(melee.ActiveComboStageIndex, 0, table.Length - 1);
        LungeStage stage = table[stageIndex];
        if (stage == null)
        {
            return;
        }

        float norm = Mathf.Clamp01(melee.ActiveAttackNormalizedTime);

        // -1 = 引き切った状態 / +1 = 打ち抜いた状態 / 0 = 中立
        float signed = EvaluateSwingWeight(
            norm, stage.peakNormalizedTime, stage.returnNormalizedTime, stage.windupRatio);

        if (Mathf.Abs(signed) < 0.001f)
        {
            return;
        }

        float windup = Mathf.Max(0f, -signed);   // 溜めの強さ 0〜1
        float strike = Mathf.Max(0f, signed);    // 打ち抜きの強さ 0〜1

        // 前後: 引いてから出る
        forward += stage.forward * strike;
        forward -= stage.windupPullbackMeters * windup;

        // 上下: 打つときは沈み、溜めでは少し伸び上がる
        up -= stage.sink * strike;
        up += stage.windupLiftMeters * windup;

        // 前傾: 打つときだけ
        pitch += stage.pitchDegrees * strike;

        // 体幹の捻り。溜めで逆へ捻り、打ち抜きで振り抜く。
        // これが「腕だけの横薙ぎ」と「肩から出る打撃」の差になる。
        float sign = Mathf.Approximately(stage.yawSign, 0f) ? -1f : Mathf.Sign(stage.yawSign);
        yaw += stage.windupYawDegrees * windup * -sign;
        yaw += stage.strikeYawDegrees * strike * sign;
    }

    /// <summary>
    /// 攻撃の重み。**負が溜め（引く）、正が打ち抜き。**
    ///
    /// 元のクリップは溜めが0フレームで 0→1→0 しか無いため、
    /// ここで「引く → 打つ → 戻る」の3段に作り直している。
    ///
    ///   0 〜 windupEnd : 0 → -1（引く。ゆっくり）
    ///   windupEnd 〜 peak : -1 → +1（打ち抜く。速く）
    ///   peak 〜 end : +1 → 0（戻す）
    /// </summary>
    static float EvaluateSwingWeight(float norm, float peak, float end, float windupRatio)
    {
        peak = Mathf.Clamp(peak, 0.02f, 1f);
        end = Mathf.Clamp(end, peak + 0.01f, 1f);

        if (norm >= end)
        {
            return 0f;
        }

        float windupEnd = peak * Mathf.Clamp(windupRatio, 0.1f, 0.9f);

        if (norm <= windupEnd)
        {
            // 引き。ease-in-out でためる。
            float t = windupEnd <= 0.0001f ? 1f : Mathf.Clamp01(norm / windupEnd);
            return -Mathf.SmoothStep(0f, 1f, t);
        }

        if (norm <= peak)
        {
            // 打ち抜き。-1 から +1 へ一気に振る。ここだけ速度を立てる。
            float t = Mathf.Clamp01((norm - windupEnd) / Mathf.Max(0.0001f, peak - windupEnd));
            float eased = 1f - (1f - t) * (1f - t) * (1f - t);   // 強い ease-out
            return Mathf.Lerp(-1f, 1f, eased);
        }

        // 振り抜いたあとの戻り。
        float r = Mathf.Clamp01((norm - peak) / (end - peak));
        return 1f - Mathf.SmoothStep(0f, 1f, r);
    }

    void TrackLandingEdge(float unscaledDt)
    {
        if (!enableLandingCompression || controller == null)
        {
            _wasGrounded = controller == null || controller.IsGroundedNow;
            return;
        }

        bool grounded = controller.IsGroundedNow;

        if (grounded && !_wasGrounded)
        {
            float fallSpeed = Mathf.Abs(controller.CurrentVerticalVelocity);
            if (fallSpeed >= landingMinFallSpeed)
            {
                _landingStrength01 = Mathf.Clamp01(
                    Mathf.InverseLerp(landingMinFallSpeed, landingMaxFallSpeed, fallSpeed));
                _landingTimer = 0f;
            }
        }

        _wasGrounded = grounded;

        if (_landingTimer >= 0f)
        {
            _landingTimer += unscaledDt;
            if (_landingTimer > landingSinkSeconds + landingRiseSeconds)
            {
                _landingTimer = -1f;
            }
        }
    }

    void AccumulateLanding(ref float up, ref float pitch)
    {
        if (_landingTimer < 0f)
        {
            return;
        }

        float sink = Mathf.Lerp(landingSinkMinMeters, landingSinkMaxMeters, _landingStrength01);
        float weight;

        if (_landingTimer <= landingSinkSeconds)
        {
            float t = Mathf.Clamp01(_landingTimer / landingSinkSeconds);
            // 沈みは速く
            weight = 1f - (1f - t) * (1f - t);
        }
        else
        {
            float t = Mathf.Clamp01((_landingTimer - landingSinkSeconds) / landingRiseSeconds);
            weight = 1f - Mathf.SmoothStep(0f, 1f, t);
        }

        up -= sink * weight;
        pitch += landingPitchDegrees * _landingStrength01 * weight;
    }

    void TrackDodgeEdge(float unscaledDt)
    {
        if (!enableDodgeCrouch)
        {
            _wasDodging = false;
            _dodgeTimer = -1f;
            return;
        }

        bool dodging = PlayerDodgeController.IsDodging;

        if (dodging && !_wasDodging)
        {
            _dodgeTimer = 0f;
        }

        _wasDodging = dodging;

        if (_dodgeTimer >= 0f)
        {
            _dodgeTimer += unscaledDt;
            if (!dodging && _dodgeTimer > dodgeDurationSeconds)
            {
                _dodgeTimer = -1f;
            }
            else if (_dodgeTimer > dodgeDurationSeconds * 1.5f)
            {
                _dodgeTimer = -1f;
            }
        }
    }

    void AccumulateDodge(ref float up, ref float pitch)
    {
        if (_dodgeTimer < 0f)
        {
            return;
        }

        float norm = Mathf.Clamp01(_dodgeTimer / Mathf.Max(dodgeDurationSeconds, 0.01f));
        float sinkNorm = Mathf.Clamp01(_dodgeTimer / Mathf.Max(dodgeSinkSeconds, 0.01f));

        float weight;
        if (norm <= dodgeRecoverFrom)
        {
            weight = 1f - (1f - sinkNorm) * (1f - sinkNorm);
        }
        else
        {
            float t = Mathf.Clamp01((norm - dodgeRecoverFrom) / Mathf.Max(1f - dodgeRecoverFrom, 0.01f));
            weight = 1f - Mathf.SmoothStep(0f, 1f, t);
        }

        up -= dodgeSinkMeters * weight;
        pitch += dodgeLeanDegrees * weight;
    }

    void TrackHitRecoil(float unscaledDt)
    {
        if (_hitRecoilTimer < 0f)
        {
            return;
        }

        _hitRecoilTimer += unscaledDt;
        if (_hitRecoilTimer > hitRecoilSeconds)
        {
            _hitRecoilTimer = -1f;
        }
    }

    void AccumulateHitRecoil(ref float forward, ref float right, ref float pitch, ref float roll)
    {
        if (_hitRecoilTimer < 0f)
        {
            return;
        }

        float t = Mathf.Clamp01(_hitRecoilTimer / Mathf.Max(hitRecoilSeconds, 0.01f));
        float weight = (1f - Mathf.SmoothStep(0f, 1f, t)) * _hitRecoilStrength01;

        Transform facing = _facing != null ? _facing : transform;

        // 攻撃が飛んできた向きの逆＝押される向き
        Vector3 push = -_hitRecoilDirectionWorld;
        float localForward = Vector3.Dot(push, facing.forward);
        float localRight = Vector3.Dot(push, facing.right);

        forward += hitRecoilMeters * localForward * weight;
        right += hitRecoilMeters * localRight * weight;
        pitch -= hitRecoilDegrees * localForward * weight;
        roll += hitRecoilDegrees * localRight * weight * 0.6f;
    }

    void OnDisable()
    {
        if (spineBone != null)
        {
            spineBone.localPosition = _spineBaseLocalPosition;
        }
    }
}
