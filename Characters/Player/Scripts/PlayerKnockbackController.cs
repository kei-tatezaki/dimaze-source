using System;
using UnityEngine;

/// <summary>
/// 敵ヒット時のノックバック。瞬間座標移動ではなく速度を <see cref="CharacterController.Move"/> で積分する。
/// 接地で「たたきつけ」側トリガー、短い硬直後に通常移動へ戻す。
/// </summary>
[RequireComponent(typeof(CharacterController))]
[DefaultExecutionOrder(70)]
public class PlayerKnockbackController : MonoBehaviour
{
    enum Phase
    {
        Idle,
        InAir,
        Landing,

        /// <summary>吹っ飛ばない軽い被弾。その場でのけぞって、少しだけ操作が止まる。</summary>
        Stagger,
    }

    [SerializeField] CharacterController characterController;
    [SerializeField] Animator animator;

    [Header("飛ばし（ワールド水平基準）")]
    [Tooltip("水平方向の初速（m/s）。MeleeDamageHitbox 側の値をそのまま渡す想定。")]
    [SerializeField, Min(0f)] float defaultHorizontalLaunchSpeed = 9f;
    [Tooltip("上方向初速（m/s）。")]
    [SerializeField, Min(0f)] float defaultVerticalLaunchSpeed = 4.5f;
    [SerializeField, Min(0f)] float gravity = -22f;
    [Tooltip("水平速度の減衰（1/s）。大きいほど早く水平が抜ける。")]
    [SerializeField, Min(0f)] float horizontalDrag = 3.2f;

    [Header("Animator（Animator Controller に同名トリガーを追加）")]
    [SerializeField] string airKnockbackTrigger = "KnockbackAir";
    [SerializeField] string landKnockbackTrigger = "KnockbackLand";
    [Tooltip("接地判定の安定用。吹き飛び開始直後はこの秒数は着地扱いにしない。")]
    [SerializeField, Min(0f)] float minAirborneSecondsBeforeLand = 0.08f;

    [Header("着地硬直")]
    [SerializeField] string landingStateName = "Knockback Land";
    [SerializeField] string airKnockbackStateName = "Knockback Air";
    [Tooltip("着地ステートの normalizedTime がこの値以上になったら復帰（1=クリップ終端まで）。")]
    [SerializeField, Range(0.35f, 1.05f)] float landingAnimationCompleteNormalizedTime = 0.72f;
    [Tooltip("Animator 未設定／ステート検知できない場合のフォールバック秒数。")]
    [SerializeField, Min(0f)] float landingRecoverySeconds = 0.22f;
    [Tooltip("着地硬直の最大待機秒数（ループ防止）。downPoseHoldSeconds の分だけ自動で引き伸ばされる。")]
    [SerializeField, Min(0.2f)] float maxLandingRecoverySeconds = 1.15f;

    [Header("ダウン継続（倒れた姿勢での寝かせ時間）")]
    [Tooltip("Knockback Land クリップのこの normalizedTime に達するまでは等速で叩きつける。ここを越えてから初めてスローに落とす。"
        + "叩きつけの着地が終わる位置に合わせること（小さすぎると倒れ切る前にスローになり、大きすぎると起き上がりがスローになる）。")]
    [SerializeField, Range(0.05f, 0.9f)] float downPoseNormalizedTime = 0.55f;
    [Tooltip("倒れた後の再生速度。1=等速、0=完全停止。0.1〜0.25 くらいが『地面に倒れたままゆっくり』の見え方になる。")]
    [SerializeField, Range(0f, 1f)] float downPoseAnimatorSpeed = 0.15f;
    [Tooltip("倒れた姿勢でスロー再生を続ける秒数（実時間）。ここだけを増やせば『倒れる速さ』は変えずにダウン時間が伸びる。0 で従来どおり。")]
    [SerializeField, Min(0f)] float downPoseHoldSeconds = 0.45f;
    [Header("起き上がり（11/04）")]
    [Tooltip("ON: 倒れた後、GetUp ステート（hero_getUp：あお向けから起きて片膝 → 立つ）を再生してから操作を返す。"
        + "ダウン全体の長さが前とほぼ同じになるよう、寝かせる時間を getUpDownHoldSeconds に縮める。OFF で前の動き（立ち姿へ 0.1 秒で切り替え）。")]
    [SerializeField] bool useGetUpClip = true;
    [SerializeField] string getUpStateName = "GetUp";
    [Tooltip("Knockback Land（あお向けで跳ねるクリップ）がこの normalizedTime まで進んだら起き上がりを始める。0.3 ≒ 跳ね終わり。"
        + "実測（11/04）では前の作りは 0.53 で立ち姿へ切り替わっていた（倒れた姿勢のスローには届いていなかった）。")]
    [SerializeField, Range(0.05f, 0.9f)] float getUpStartLandNormalizedTime = 0.30f;
    [SerializeField, Min(0.01f)] float getUpCrossFadeSeconds = 0.08f;
    [Tooltip("起き上がりがこの normalizedTime まで進んだら操作を返す（残りは立ち姿へ混ぜる）。0.72 で、ダウン全体の長さが前とほぼ同じ。")]
    [SerializeField, Range(0.3f, 1f)] float getUpEndNormalizedTime = 0.72f;
    bool getUpActive;
    float getUpStartClock;
    bool UseGetUp => useGetUpClip && animator != null && animator.isActiveAndEnabled
        && !string.IsNullOrEmpty(getUpStateName) && animator.HasState(0, Animator.StringToHash(getUpStateName));

    [Tooltip("Animator からクリップ長を取れない場合の着地硬直秒数。")]
    [SerializeField, Min(0.15f)] float landingHoldFallbackSeconds = 0.85f;
    [Tooltip("この秒数を超えても着地できない場合は強制復帰（Knockback Air ループ防止）。")]
    [SerializeField, Min(0.2f)] float maxKnockbackAirSeconds = 0.85f;
    [Tooltip("吹っ飛び開始からの最大秒数（実時間）。超えたら強制復帰。")]
    [SerializeField, Min(0.5f)] float maxKnockbackSessionSeconds = 2.2f;
    [Tooltip("有効化直後はノックバック着地硬直に入らない（スポーン直後の誤検知防止）。")]
    [SerializeField, Min(0f)] float spawnKnockbackGraceSeconds = 0.65f;
    [Tooltip("復帰時に戻す Locomotion ステート（PlayerAnimator の Idle Walk Run Blend 等）。")]
    [SerializeField] string locomotionBlendStateName = "Idle Walk Run Blend";
    [SerializeField, Min(0.02f)] float returnToLocomotionCrossFadeSeconds = 0.1f;
    [SerializeField, Min(0.05f)] float groundProbeDistance = 0.35f;

    [Header("ダウン中の無敵（10/16）")]
    [Tooltip("ON: 吹っ飛んでから起き上がり終わるまで、ダメージを受けない（倒れている所への追い打ちで死なないように）。のけぞり（Stagger）は対象外。")]
    [SerializeField] bool invulnerableWhileDown = true;
    [Tooltip("起き上がって操作が戻ったあとも、この秒数だけ無敵を残す（立ち上がった瞬間に重ねられないように）。")]
    [SerializeField, Min(0f)] float getUpGraceSeconds = 0.35f;
    float downGraceUntil;

    /// <summary>ダウン中（吹っ飛び〜着地〜起き上がり）と、起き上がった直後の猶予。プレイヤーへのダメージを止める。</summary>
    public static bool IsDownInvulnerable =>
        s_instance != null && s_instance.isActiveAndEnabled && s_instance.invulnerableWhileDown
        && (s_instance.phase == Phase.InAir || s_instance.phase == Phase.Landing || Time.time < s_instance.downGraceUntil);

    [Header("被弾向き")]
    [Tooltip("吹っ飛び開始時に、攻撃が来た方向（ノックバック逆方向）へ体を向ける。")]
    [SerializeField] bool faceAttackSourceOnKnockback = true;

    [Header("のけぞり（吹っ飛ばない軽い被弾）")]
    [Tooltip("のけぞりで操作が止まる秒数。")]
    [SerializeField, Min(0.05f)] float staggerSeconds = 0.4f;
    [Tooltip("のけぞりに使う Animator ステート名。")]
    [SerializeField] string staggerStateName = "Stun";
    [Tooltip("のけぞりクリップのどこから再生するか。0 だと止めている間に構えの絵が出ることがある。")]
    [SerializeField, Range(0f, 0.5f)] float staggerEntryNormalizedTime = 0.1f;

    [Header("吹っ飛びの頭に hero_hit を挟む")]
    [Tooltip("ON: 吹っ飛ぶ一撃でも、まず hero_hit（Stun ステート）で食らった絵を出し、\n"
        + "ヒットストップはその絵で止める。明けてから hero_hit を流しながら飛び、途中で Knockback Air へ繋ぐ。\n"
        + "OFF: 従来どおり即 KnockbackAir トリガ（止めている間は立ち姿のまま）。")]
    [SerializeField] bool playHitBeforeKnockback = true;
    [Tooltip("hero_hit のどこから入るか。0.2〜0.35 がのけぞりの頂点付近（止め絵になる）。")]
    [SerializeField, Range(0f, 0.6f)] float knockbackHitEntryNormalizedTime = 0.22f;
    [Tooltip("ヒットストップが明けてから hero_hit を流す秒数（Animator と同じ時間）。この間も体は飛んでいる。")]
    [SerializeField, Min(0f)] float knockbackHitLeadSeconds = 0.2f;
    [Tooltip("hero_hit → Knockback Air のクロスフェード秒数。")]
    [SerializeField, Min(0.01f)] float knockbackHitToAirCrossFadeSeconds = 0.14f;

    /// <summary>吹っ飛び開始時に hero_hit を再生中で、まだ Knockback Air へ繋いでいない。</summary>
    bool hitLeadPending;

    Phase phase = Phase.Idle;
    Vector3 horizontalVelocity;
    float verticalVelocity;
    float airTime;
    float landingPhaseStartClock;
    float landingHoldUntilClock;
    float spawnGraceEndsAtUnscaled;
    float knockbackImmuneUntilUnscaled;

    /// <summary>
    /// 吹っ飛び開始からの経過時間。**Animator と同じ速度で進む**のが要点。
    ///
    /// プレイヤーの Animator は通常 UpdateMode=Normal（timeScale 依存）で、
    /// 吸収スロー中だけ PlayerAbsorbTimeSlowdown が UnscaledTime に切り替える。
    /// <see cref="PlayerAbsorbState.PlayerMotionDeltaTime"/> はまさにその2状態と一致するので、
    /// これを積むとアニメとコードのタイマーが絶対にズレない。
    ///
    /// 実時間（unscaledTime）で数えていた頃は、被弾ヒットストップ（timeScale 0.04）中に
    /// アニメだけ止まってタイマーだけ進み、ノックバック／ダウンの遷移が終わる前に
    /// 硬直が明けて Locomotion へ戻されていた。＝「攻撃中に被弾すると何も起きない」の正体。
    /// </summary>
    float knockbackClock;
    Health health;    SimpleSwordAttack swordAttack;

    bool knockbackSessionActive;

    float staggerClock;
    float staggerSecondsActive;

    /// <summary>のけぞりを「凍結」として使っている間（FrostStatus）。Animator を止め、連打で縮められる。</summary>
    bool freezeActive;

    /// <summary>凍結中（のけぞりの止め方を借りている）。攻撃・回避・スキルは KnockbackLock で全部止まる。</summary>
    public bool IsFrozen => freezeActive && phase == Phase.Stagger;

    /// <summary>凍結の残り秒数（Animator と同じ Δt で数える）。</summary>
    public float FrozenRemainingSeconds => IsFrozen ? Mathf.Max(0f, staggerSecondsActive - staggerClock) : 0f;

    static PlayerKnockbackController s_instance;

    /// <summary>ノックバックが実際に始まった直後（スクロール詠唱中断など）。</summary>
    public static event Action KnockbackStarted;

    /// <summary>吹っ飛びが地面に落ちた瞬間（2026-10-19）。(体, 落ちた瞬間の水平速度, 縦速度)。激突の砂煙などが聞く。</summary>
    public static event Action<Transform, Vector3, float> KnockbackLanded;

    [Header("着地で滑る（2026-10-19）。0 で滑らない＝前のまま")]
    [Tooltip("落ちた瞬間の水平速度の何割で、地面を滑らせるか。")]
    [SerializeField, Range(0f, 1f)] float landingSlideFraction = 0.45f;
    [Tooltip("滑りが止まるまでの減速（m/s²）。")]
    [SerializeField] float landingSlideFriction = 7f;
    [Tooltip("空中で速度が落ちても、最初に飛ばされた速さのこの割合では必ず滑る。")]
    [SerializeField, Range(0f, 1f)] float landingSlideFromLaunch = 0.4f;
    Vector3 landingSlideVelocity;
    Vector3 lastLaunchHorizontal;

    /// <summary>着地して滑っている最中の速度（滑っていなければ 0）。</summary>
    public Vector3 LandingSlideVelocity => phase == Phase.Landing ? landingSlideVelocity : Vector3.zero;

    /// <summary>吹っ飛び〜着地硬直の間、プレイヤー操作を止めるために参照する。</summary>
    public static bool IsKnockbackLockActive =>
        s_instance != null && s_instance.isActiveAndEnabled && s_instance.BlockStandardMovement;
    public bool BlockStandardMovement => phase != Phase.Idle;

    /// <summary>吹っ飛び／着地硬直中は移動ブレンドを送らない（Animator 未設定でも抑止）。</summary>
    public bool IsDrivingKnockbackAnimator => phase != Phase.Idle;

    /// <summary>ノックバック免疫中（wallBody スキル等）。この間は敵ヒットで吹っ飛ばされない。</summary>
    public bool IsKnockbackImmune => Time.unscaledTime < knockbackImmuneUntilUnscaled;

    /// <summary>倒れた姿勢でスローにしている秒数。叩きつけ／起き上がり自体の速度は変えない。</summary>
    float DownPoseHoldSeconds => UseGetUp ? 0f : Mathf.Max(0f, downPoseHoldSeconds);   // 起き上がりを使うときは倒れた姿勢のスローを使わない

    /// <summary>倒れた後のスロー再生速度。0 なら完全停止（従来挙動）。</summary>
    float DownPoseAnimatorSpeed => Mathf.Clamp01(downPoseAnimatorSpeed);

    /// <summary>寝かせた分だけ、着地硬直の上限も後ろにずらす（途中で切られて棒立ちにならないように）。</summary>
    float MaxLandingRecoverySecondsScaled => maxLandingRecoverySeconds + DownPoseHoldSeconds;

    /// <summary>同じく、セッション全体の強制終了までの猶予も延ばした分だけ後ろにずらす。</summary>
    float MaxKnockbackSessionSecondsScaled => maxKnockbackSessionSeconds + DownPoseHoldSeconds;

    /// <summary>
    /// SimpleSwordAttack が毎フレーム animator.speed を 1 に戻すので、
    /// 向こうから掛け合わせてもらうための倍率。倒れた後のスロー中だけ 1 未満。
    /// 叩きつけ（Knockback Land の前半）は必ず 1 のまま。
    /// </summary>
    public float AnimatorSpeedScale => IsFrozen ? 0f : (downHoldActive ? DownPoseAnimatorSpeed : 1f);

    /// <summary>一定時間ノックバックを無効化する。既存の免疫より長い場合のみ延長する。</summary>
    public void GrantKnockbackImmunity(float seconds)
    {
        if (seconds <= 0f)
            return;

        float until = Time.unscaledTime + seconds;
        if (until > knockbackImmuneUntilUnscaled)
            knockbackImmuneUntilUnscaled = until;
    }

    void OnEnable()
    {
        if (!RegistersAsPlayerKnockbackAuthority())
            return;

        s_instance = this;
        ResetForSpawn();
    }

    bool RegistersAsPlayerKnockbackAuthority() => CompareTag("Player");

    /// <summary>スポーン直後の誤着地硬直を防ぐ。PersistentSceneLoadFlow / PlayerSpawnLocomotionWarmup からも呼ぶ。</summary>
    public void ResetForSpawn()
    {
        CancelDownPoseHold();
        hitLeadPending = false;
        phase = Phase.Idle;
        knockbackSessionActive = false;
        knockbackClock = 0f;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        airTime = 0f;
        knockbackImmuneUntilUnscaled = 0f;
        spawnGraceEndsAtUnscaled = Time.unscaledTime + Mathf.Max(0f, spawnKnockbackGraceSeconds);
    }

    void OnDisable()
    {
        CancelDownPoseHold();
        if (s_instance == this)
            s_instance = null;
    }

    void Awake()
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        health = GetComponent<Health>();        if (swordAttack == null)
            swordAttack = this.GetComponentOrNull<SimpleSwordAttack>() ?? GetComponentInChildren<SimpleSwordAttack>(true);

    }

    /// <summary>
    /// 敵ヒットから呼ぶ。成功したら true（呼び出し元はワープ不要）。
    /// </summary>
    public bool TryBeginKnockback(Vector3 worldHorizontalDir, float horizontalSpeed, float verticalSpeed)
    {
        if (!isActiveAndEnabled || characterController == null || !characterController.enabled)
            return false;
        if (health != null && health.IsDead)
            return false;

        // 免疫中はノックバックを完全に無効化する。true を返して呼び出し元のフォールバック（瞬間移動）も止める。
        if (IsKnockbackImmune)
            return true;

        // 軽い一撃（既定で 10 以下）は吹っ飛ばさず、その場でのけぞるだけにする。
        // のけぞり自体は PlayerHitReaction がダメージ確定の時点で始めているので、
        // ここでは要求を捨てるだけ。true を返すのは、呼び出し元のフォールバック
        // （CharacterController を切っての瞬間移動）まで止めたいため。
        if (PlayerHitReaction.RecentHitWasLight())
            return true;

        PlayerDodgeController.CancelActiveDodgeForExternalHitReaction();

        worldHorizontalDir.y = 0f;
        if (worldHorizontalDir.sqrMagnitude < 1e-8f)
            return false;
        worldHorizontalDir.Normalize();

        float hs = horizontalSpeed > 0f ? horizontalSpeed : defaultHorizontalLaunchSpeed;
        float vs = verticalSpeed > 0f ? verticalSpeed : defaultVerticalLaunchSpeed;

        if (phase == Phase.InAir)
        {
            float cur = new Vector2(horizontalVelocity.x, horizontalVelocity.z).magnitude;
            if (hs <= cur + 0.25f && vs <= verticalVelocity + 0.25f)
            {
                if (faceAttackSourceOnKnockback)
                    FaceAttackSource(worldHorizontalDir);
                return true;
            }
        }

        horizontalVelocity = worldHorizontalDir * hs;
        lastLaunchHorizontal = horizontalVelocity;
        verticalVelocity = vs;
        airTime = 0f;
        knockbackSessionActive = true;
        knockbackClock = 0f;
        phase = Phase.InAir;
        // 攻撃モーション中に被弾した場合、攻撃状態機械とノックバックが同時にAnimatorを
        // 制御して被弾後アニメが固定される不具合を防ぐため、攻撃を明示的に中断する。
        if (swordAttack != null)
            swordAttack.InterruptForHitReaction();


        if (faceAttackSourceOnKnockback)
            FaceAttackSource(worldHorizontalDir);

        // まず hero_hit で「食らった」絵を出す。KnockbackAir トリガを即投げると、
        // AnyState の遷移（0.06 秒）がヒットストップ（timeScale 0.01）で実時間数秒に伸び、
        // 止めている間ずっと立ち姿のまま → 明けた瞬間いきなり倒れる、に見えていた。
        if (!TryPlayHitLeadIn()
            && animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(airKnockbackTrigger)
            && HasAnimatorTrigger(animator, airKnockbackTrigger))
            animator.SetTrigger(airKnockbackTrigger);

        KnockbackStarted?.Invoke();
        return true;
    }

    /// <summary>
    /// 吹っ飛ばない軽い被弾のリアクション。その場でのけぞり、短く操作が止まる。
    ///
    /// <para>
    /// 吹っ飛びと同じ <see cref="Phase"/> に乗せているのは、
    /// 「操作を止める」「移動ブレンドを送らない」「回避・スキルを受け付けない」の 3 つが
    /// すべて <c>phase != Idle</c> に紐づいているため。別仕掛けで止めると、
    /// のけぞり中にスキルが撃てる・走りのアニメに上書きされる、といった穴が開く。
    /// </para>
    /// </summary>
    /// <param name="awayFromAttacker">殴られた向き（攻撃者からプレイヤーへ）。0 なら向きを変えない。</param>
    /// <param name="seconds">操作を止める秒数。0 以下なら既定値。</param>
    public bool TryBeginStagger(Vector3 awayFromAttacker, float seconds = 0f)
    {
        if (!isActiveAndEnabled || characterController == null || !characterController.enabled)
            return false;
        if (health != null && health.IsDead)
            return false;

        // 本物の吹っ飛びが走っている最中は、のけぞりで上書きしない。
        // 空中で軽い一撃をもらうたびに落下が止まると、浮いたまま固まる。
        if (phase == Phase.InAir || phase == Phase.Landing)
            return false;

        PlayerDodgeController.CancelActiveDodgeForExternalHitReaction();

        // 普通ののけぞりは凍結を上書きする（＝殴られて氷が割れた）。凍結は TryBeginFreeze が立て直す。
        freezeActive = false;
        phase = Phase.Stagger;
        staggerClock = 0f;
        staggerSecondsActive = seconds > 0f ? seconds : Mathf.Max(0.05f, staggerSeconds);
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        knockbackSessionActive = false;
        knockbackClock = 0f;

        // 攻撃モーション中に食らったら、攻撃側にも手を引かせる。
        // 両方が Animator を触ると被弾後の絵が固定される（吹っ飛びと同じ理由）。
        if (swordAttack != null)
            swordAttack.InterruptForHitReaction();

        FaceHitDirection(awayFromAttacker);
        PlayStaggerAnimation();

        KnockbackStarted?.Invoke();
        return true;
    }

    /// <summary>
    /// 凍結を始める（FrostStatus から）。のけぞりの仕組みで操作を止め、Animator を止めて固まった絵にする。
    /// 吹っ飛び中は凍らせない（空中で固まると落ちなくなる）。
    /// </summary>
    [Header("麻痺（2026-10-19）")]
    [Tooltip("麻痺で縛られたときのステート（hero_mx_Electrocuted）。空・無ければふつうののけぞり。")]
    [SerializeField] string paralysisStateName = "Paralyzed";
    [Tooltip("麻痺のモーションをクリップのどこから始めるか（秒）。立ったまま痺れる所。")]
    [SerializeField, Min(0f)] float paralysisClipStartSeconds = 0.3f;

    /// <summary>麻痺（雷）で縛る。動けない間、感電して痺れるモーションを出す。</summary>
    public bool TryBeginParalysis(float seconds)
    {
        if (!TryBeginStagger(Vector3.zero, Mathf.Max(0.05f, seconds)))
            return false;
        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(paralysisStateName))
        {
            int hash = Animator.StringToHash(paralysisStateName);
            if (animator.HasState(0, hash))
            {
                float len = 8.07f;
                var clips = animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.animationClips : null;
                if (clips != null)
                    for (int i = 0; i < clips.Length; i++)
                        if (clips[i] != null && clips[i].name.Contains("Electrocuted")) { len = clips[i].length; break; }
                animator.Play(hash, 0, Mathf.Clamp01(paralysisClipStartSeconds / Mathf.Max(0.1f, len)));
                animator.Update(0f);
            }
        }
        return true;
    }

    public bool TryBeginFreeze(float seconds)
    {
        if (!TryBeginStagger(Vector3.zero, Mathf.Max(0.05f, seconds)))
            return false;
        freezeActive = true;
        return true;
    }

    /// <summary>連打で凍結を縮める。経過時間より短くはしない。</summary>
    public void ShortenFreeze(float seconds)
    {
        if (!IsFrozen || seconds <= 0f)
            return;
        staggerSecondsActive = Mathf.Max(staggerClock, staggerSecondsActive - seconds);
    }

    /// <summary>凍結をすぐ終える（氷が割れた）。</summary>
    public void EndFreeze()
    {
        if (!IsFrozen)
            return;
        freezeActive = false;
        EndKnockbackRecovery();
    }

    /// <summary>殴られた向きへ背を向ける。向きが 0 のときは何もしない。</summary>
    public void FaceHitDirection(Vector3 awayFromAttacker)
    {
        if (!faceAttackSourceOnKnockback)
            return;

        awayFromAttacker.y = 0f;
        if (awayFromAttacker.sqrMagnitude < 1e-8f)
            return;

        FaceAttackSource(awayFromAttacker.normalized);
    }

    /// <summary>
    /// 吹っ飛びの頭に hero_hit（Stun）を遷移なしで差し込む。成功したら true。
    /// 続きの Knockback Air へは LateUpdate が <see cref="knockbackHitLeadSeconds"/> 後に繋ぐ。
    /// </summary>
    bool TryPlayHitLeadIn()
    {
        hitLeadPending = false;
        if (!playHitBeforeKnockback || animator == null || !animator.isActiveAndEnabled
            || string.IsNullOrEmpty(staggerStateName) || string.IsNullOrEmpty(airKnockbackStateName))
            return false;

        int hitHash = Animator.StringToHash(staggerStateName);
        int airHash = Animator.StringToHash(airKnockbackStateName);
        if (!animator.HasState(0, hitHash) || !animator.HasState(0, airHash))
            return false;

        if (!string.IsNullOrEmpty(airKnockbackTrigger))
            animator.ResetTrigger(airKnockbackTrigger);

        animator.Play(hitHash, 0, Mathf.Clamp01(knockbackHitEntryNormalizedTime));
        animator.Update(0f);
        hitLeadPending = true;
        return true;
    }

    /// <summary>hero_hit から Knockback Air へ繋ぐ。</summary>
    void FinishHitLeadIn()
    {
        if (!hitLeadPending)
            return;
        hitLeadPending = false;

        if (animator == null || !animator.isActiveAndEnabled)
            return;

        animator.CrossFadeInFixedTime(
            Animator.StringToHash(airKnockbackStateName),
            Mathf.Max(0.01f, knockbackHitToAirCrossFadeSeconds),
            0);
    }

    void PlayStaggerAnimation()
    {
        if (animator == null || !animator.isActiveAndEnabled || string.IsNullOrEmpty(staggerStateName))
            return;

        int hash = Animator.StringToHash(staggerStateName);
        if (!animator.HasState(0, hash))
            return;

        // CrossFade ではなく Play。
        // 被弾ヒットストップ中は timeScale がほぼ 0 なので、遷移時間を持たせると
        // 「立ちポーズのまま固まる」絵になる。当たった瞬間にのけぞりの絵へ飛ばし、
        // そこから世界を止めたい。Update(0) はその姿勢をこのフレームのうちに確定させる。
        animator.Play(hash, 0, Mathf.Clamp01(staggerEntryNormalizedTime));
        animator.Update(0f);
    }

    void LateUpdate()
    {
        if (phase == Phase.Idle)
            return;

        // 死亡アニメを止めたままにしない。ダウン中に死んだら即座に再生を戻す。
        if (health != null && health.IsDead)
            CancelDownPoseHold();

        if (ShouldForceEndSession())
        {
            EndKnockbackRecovery();
            return;
        }

        if (characterController == null || !characterController.enabled)
        {
            EndKnockbackRecovery();
            return;
        }

        // Animator と同じ Δt で積む。ヒットストップ中は吹っ飛びも一緒に止まり、
        // 明けた瞬間に動き出す（PlayerHitImpact が狙っている「溜めてから爆発する」形）。
        float dt = PlayerAbsorbState.PlayerMotionDeltaTime;
        if (dt <= 0f)
            return;

        knockbackClock += dt;

        if (phase == Phase.Stagger)
        {
            // Animator と同じ Δt で数える。ヒットストップ中はのけぞりも一緒に止まり、
            // 明けてから続きが動く。
            staggerClock += dt;
            if (staggerClock >= staggerSecondsActive)
                EndKnockbackRecovery();
            return;
        }

        if (phase == Phase.InAir)
        {
            // hero_hit を流しきったら Knockback Air へ。止めている間は dt が極小なので、
            // 明けてから knockbackHitLeadSeconds だけ hero_hit のまま飛ぶ。
            if (hitLeadPending && knockbackClock >= knockbackHitLeadSeconds)
                FinishHitLeadIn();

            airTime += dt;
            verticalVelocity += gravity * dt;
            float drag = Mathf.Exp(-Mathf.Max(0f, horizontalDrag) * dt);
            horizontalVelocity *= drag;

            Vector3 delta = horizontalVelocity * dt + Vector3.up * verticalVelocity * dt;
            characterController.Move(delta);

            if (ShouldForceEndAirborne())
            {
                if (IsEffectivelyGrounded())
                    BeginLandingPhase();
                else
                    EndKnockbackRecovery();
                return;
            }

            if (ShouldBeginLanding())
                BeginLandingPhase();
        }
        else if (phase == Phase.Landing)
        {
            Vector3 slide = Vector3.zero;
            if (landingSlideVelocity.sqrMagnitude > 1e-4f)
            {
                slide = landingSlideVelocity * dt;
                landingSlideVelocity = Vector3.MoveTowards(landingSlideVelocity, Vector3.zero, Mathf.Max(0.01f, landingSlideFriction) * dt);
            }
            characterController.Move(slide + Vector3.down * 0.02f);
            TickDownPoseHold(dt);
            TryStartGetUp(false);
            if (ShouldEndLandingPhase())
            {
                // 起き上がりの前に復帰の条件が来たら（上限の秒数など）、立ち姿へ切り替えずに起き上がりを始める
                if (UseGetUp && !getUpActive && !(health != null && health.IsDead) && !(forcedDownUntilClock > 0f && knockbackClock < forcedDownUntilClock))
                    TryStartGetUp(true);
                else
                    EndKnockbackRecovery();
            }
        }
    }

    /// <summary>
    /// 倒れ切ったフレームから Animator をスロー再生に落とし、指定秒だけ寝かせてから等速へ戻す。
    ///
    /// Knockback Land は「地面に叩きつけられる」クリップなので、
    /// クリップ全体を遅回しにすると衝撃が消えて浮いて見える。
    /// <see cref="downPoseNormalizedTime"/> までは必ず等速で叩きつけ、
    /// 倒れ切ってからだけ <see cref="downPoseAnimatorSpeed"/> に落とす。
    /// </summary>
    void TickDownPoseHold(float dt)
    {
        if (downHoldDone || DownPoseHoldSeconds <= 0f)
            return;

        if (animator == null || !animator.isActiveAndEnabled || string.IsNullOrEmpty(landingStateName))
        {
            downHoldDone = true;
            return;
        }

        if (!downHoldActive)
        {
            // 遷移中は GetCurrentAnimatorStateInfo がまだ Air を返すので待つ。
            if (animator.IsInTransition(0))
                return;

            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            if (!info.IsName(landingStateName))
                return;
            if (info.normalizedTime < downPoseNormalizedTime)
                return;

            downHoldActive = true;
            downHoldRemaining = DownPoseHoldSeconds;
            animator.speed = DownPoseAnimatorSpeed;
            return;
        }

        downHoldRemaining -= dt;
        if (downHoldRemaining > 0f)
        {
            // SimpleSwordAttack 等に上書きされていても毎フレーム押さえ込む。
            float slow = DownPoseAnimatorSpeed;
            if (!Mathf.Approximately(animator.speed, slow))
                animator.speed = slow;
            return;
        }

        downHoldActive = false;
        downHoldDone = true;
        RestoreAnimatorSpeed();
    }

    /// <summary>倒れて跳ね終わったら起き上がりを始める（「すぐ起き上がられると困る」ダウンの間は待つ）。</summary>
    void TryStartGetUp(bool force)
    {
        if (getUpActive || !UseGetUp || (health != null && health.IsDead))
            return;
        if (forcedDownUntilClock > 0f && knockbackClock < forcedDownUntilClock)
            return;
        if (!force)
        {
            if (animator.IsInTransition(0))
                return;
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            if (!info.IsName(landingStateName) || info.normalizedTime < getUpStartLandNormalizedTime)
                return;
        }
        RestoreAnimatorSpeed();
        animator.CrossFadeInFixedTime(Animator.StringToHash(getUpStateName), Mathf.Max(0.01f, getUpCrossFadeSeconds), 0);
        getUpActive = true;
        getUpStartClock = knockbackClock;
    }

    void CancelDownPoseHold()
    {
        downHoldActive = false;
        downHoldDone = true;
        downHoldRemaining = 0f;
        getUpActive = false;
        RestoreAnimatorSpeed();
    }

    bool ShouldForceEndAirborne()
    {
        if (!knockbackSessionActive)
            return false;

        float cap = maxKnockbackAirSeconds;
        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(airKnockbackStateName))
        {
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            if (info.IsName(airKnockbackStateName) && info.length > 0.01f)
                cap = Mathf.Max(cap, info.length * 1.05f);
        }

        return airTime >= cap;
    }

    bool ShouldForceEndSession() =>
        knockbackSessionActive
        && knockbackClock >= (health != null && health.IsDead
            ? maxKnockbackSessionSeconds
            : MaxKnockbackSessionSecondsScaled);

    bool ShouldBeginLanding()
    {
        if (!knockbackSessionActive)
            return false;
        if (Time.unscaledTime < spawnGraceEndsAtUnscaled)
            return false;
        if (airTime < minAirborneSecondsBeforeLand)
            return false;
        if (!IsEffectivelyGrounded())
            return false;

        return verticalVelocity <= 0.5f || airTime >= 0.22f;
    }

    bool IsEffectivelyGrounded()
    {
        if (characterController != null && characterController.isGrounded)
            return true;

        if (characterController == null)
            return false;

        Vector3 origin = transform.position + Vector3.up * 0.08f;
        float probe = Mathf.Max(0.05f, groundProbeDistance);
        return Physics.Raycast(
            origin,
            Vector3.down,
            probe,
            ~0,
            QueryTriggerInteraction.Ignore);
    }

    float pendingForcedDownSeconds;
    float forcedDownUntilClock;

    /// <summary>倒れ姿勢で Animator をスロー再生中か。スロー中は復帰判定を完全にブロックする。</summary>
    bool downHoldActive;
    /// <summary>この着地で既に寝かせ終わったか（1回の着地につき1度だけ）。</summary>
    bool downHoldDone;
    float downHoldRemaining;

    /// <summary>
    /// 次のダウンだけ、倒れている時間を指定秒まで延ばす。
    /// 石球に轢かれたときのように「すぐ起き上がられると困る」場面で使う。
    /// 通常の被弾ダウン（landingRecoverySeconds）には影響しない。
    /// 被弾時に呼ぶと、着地した瞬間から計測が始まる。
    /// </summary>
    public void RequestDownDuration(float seconds)
    {
        if (seconds <= 0f) return;
        pendingForcedDownSeconds = Mathf.Max(pendingForcedDownSeconds, seconds);
    }

    void BeginLandingPhase()
    {
        phase = Phase.Landing;
        Vector3 impactHorizontal = horizontalVelocity;
        float impactVertical = verticalVelocity;
        landingSlideVelocity = impactHorizontal * Mathf.Clamp01(landingSlideFraction);
        if (landingSlideFraction > 0f)
        {
            Vector3 fromLaunch = lastLaunchHorizontal * Mathf.Clamp01(landingSlideFromLaunch);
            if (fromLaunch.sqrMagnitude > landingSlideVelocity.sqrMagnitude)
                landingSlideVelocity = fromLaunch;
        }
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        KnockbackLanded?.Invoke(transform, impactHorizontal, impactVertical);
        landingPhaseStartClock = knockbackClock;
        landingHoldUntilClock = landingPhaseStartClock + ResolveLandingHoldSeconds();

        forcedDownUntilClock = pendingForcedDownSeconds > 0f
            ? landingPhaseStartClock + pendingForcedDownSeconds
            : 0f;
        pendingForcedDownSeconds = 0f;

        downHoldActive = false;
        downHoldDone = false;
        downHoldRemaining = 0f;

        // 低い吹っ飛びで、まだ hero_hit のまま着地した。Knockback Land へは
        // Knockback Air からしか遷移が無いので、トリガではなく直接繋ぐ。
        if (hitLeadPending)
        {
            hitLeadPending = false;
            int landHash = Animator.StringToHash(landingStateName);
            if (animator != null && animator.isActiveAndEnabled && animator.HasState(0, landHash))
            {
                animator.CrossFadeInFixedTime(landHash, Mathf.Max(0.01f, knockbackHitToAirCrossFadeSeconds), 0);
                return;
            }
        }

        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(landKnockbackTrigger)
            && HasAnimatorTrigger(animator, landKnockbackTrigger))
            animator.SetTrigger(landKnockbackTrigger);
    }

    void RestoreAnimatorSpeed()
    {
        if (animator != null && animator.isActiveAndEnabled && animator.speed < 1f)
            animator.speed = 1f;
    }

    bool ShouldEndLandingPhase()
    {
        // 倒れ姿勢の保持中は、Animator が止まっているので絶対に復帰させない。
        if (downHoldActive)
            return false;

        // 起き上がり中: 起き上がりが終わるまで待つ（上限の秒数より優先。長さはクリップの分だけ）
        if (getUpActive)
        {
            if (animator == null || !animator.isActiveAndEnabled)
                return true;
            if (knockbackClock - getUpStartClock > 1.5f)   // 万一ステートに入れなかったとき
                return true;
            if (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsName(getUpStateName))
                return false;
            AnimatorStateInfo gi = animator.GetCurrentAnimatorStateInfo(0);
            if (gi.IsName(getUpStateName))
                return gi.normalizedTime >= getUpEndNormalizedTime;
            return knockbackClock - getUpStartClock > 0.25f;   // 別のステートへ移った（立ち姿など）
        }

        // 明示的にダウン時間を指定された場合は、上限より優先して寝かせ続ける。
        if (forcedDownUntilClock > 0f && knockbackClock < forcedDownUntilClock)
            return false;

        float elapsed = knockbackClock - landingPhaseStartClock;
        if (elapsed >= MaxLandingRecoverySecondsScaled)
            return true;

        // 最低硬直だけ待ったら、アニメ完走待ちで詰まらないよう早めに復帰する。
        if (elapsed < LandingRecoverySecondsScaled)
            return false;

        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(landingStateName))
        {
            // ★ここが以前ダウンモーションを潰していた。
            // Knockback Air → Knockback Land のトランジション（叩きつけを鈍らせないよう 0.08 秒に短縮済み）より、
            // 最低硬直（landingRecoverySeconds = 0.22 秒）の方が先に切れることがある。
            // GetCurrentAnimatorStateInfo は遷移中もまだ Air を返すので
            // 「Land に入っていない＝復帰していい」と誤判定し、
            // ダウンに入る直前で Locomotion へ CrossFade して戻していた。
            // 遷移先を見て、Land へ向かっている最中なら上限まで待つ。
            if (animator.IsInTransition(0)
                && animator.GetNextAnimatorStateInfo(0).IsName(landingStateName))
                return false;

            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            if (info.IsName(landingStateName))
            {
                if (info.normalizedTime >= landingAnimationCompleteNormalizedTime)
                    return true;

                // クリップが長い／スローで normalized が進まない場合でも hold 上限で切る
                if (knockbackClock >= landingHoldUntilClock)
                    return true;

                return false;
            }
        }

        return knockbackClock >= landingHoldUntilClock || elapsed >= LandingRecoverySecondsScaled;
    }

    /// <summary>寝かせている間はコード側のタイマーだけ進むので、最低硬直も同じ分だけ後ろにずらす。</summary>
    float LandingRecoverySecondsScaled => landingRecoverySeconds + DownPoseHoldSeconds;

    float ResolveLandingHoldSeconds()
    {
        float clipLength = landingHoldFallbackSeconds;
        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(landingStateName))
        {
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            if (info.IsName(landingStateName) && info.length > 0.01f)
                clipLength = info.length;
            else
            {
                AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                if (next.IsName(landingStateName) && next.length > 0.01f)
                    clipLength = next.length;
            }
        }

        // 途中で寝かせる分、実時間ではクリップ長 + 保持時間かかる。
        float fromClip = clipLength * landingAnimationCompleteNormalizedTime + DownPoseHoldSeconds;
        return Mathf.Clamp(
            Mathf.Max(LandingRecoverySecondsScaled, fromClip),
            LandingRecoverySecondsScaled,
            MaxLandingRecoverySecondsScaled);
    }

    void EndKnockbackRecovery()
    {
        // ダウンから起き上がったなら、少しだけ無敵を残す
        if (phase == Phase.InAir || phase == Phase.Landing)
            downGraceUntil = Time.time + getUpGraceSeconds;
        freezeActive = false;
        bool fromGetUp = getUpActive;
        CancelDownPoseHold();
        hitLeadPending = false;
        forcedDownUntilClock = 0f;
        pendingForcedDownSeconds = 0f;
        phase = Phase.Idle;
        knockbackSessionActive = false;
        knockbackClock = 0f;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        airTime = 0f;
        landingHoldUntilClock = 0f;
        staggerClock = 0f;
        staggerSecondsActive = 0f;
        ForceReturnAnimatorToLocomotion(fromGetUp);
    }

    void ForceReturnAnimatorToLocomotion(bool fromGetUp = false)
    {
        // 死んでいるときに立ち姿へ戻すと、死亡モーション（よろけ・倒れる）が上書きされる。
        if (health != null && health.IsDead)
            return;

        if (animator == null || !animator.isActiveAndEnabled
            || string.IsNullOrEmpty(locomotionBlendStateName))
            return;

        if (!string.IsNullOrEmpty(airKnockbackTrigger))
            animator.ResetTrigger(airKnockbackTrigger);
        if (!string.IsNullOrEmpty(landKnockbackTrigger))
            animator.ResetTrigger(landKnockbackTrigger);

        int layer = 0;
        int hash = Animator.StringToHash(locomotionBlendStateName);
        if (!animator.HasState(layer, hash))
            return;

        // ノックバックステートに残っていても必ず Locomotion へ戻す（名前不一致で詰まるのを防ぐ）
        // 起き上がりの終わりは立ち姿なので、いつもより少し長めに混ぜてつなぎ目を消す
        animator.CrossFadeInFixedTime(
            hash,
            Mathf.Max(0.02f, fromGetUp ? Mathf.Max(returnToLocomotionCrossFadeSeconds, 0.15f) : returnToLocomotionCrossFadeSeconds),
            layer);
    }

    void FaceAttackSource(Vector3 knockbackAwayDir)
    {
        knockbackAwayDir.y = 0f;
        if (knockbackAwayDir.sqrMagnitude < 1e-6f)
            return;

        Vector3 attackFromDir = -knockbackAwayDir.normalized;
        transform.rotation = Quaternion.LookRotation(attackFromDir, Vector3.up);
    }

    static bool HasAnimatorTrigger(Animator anim, string name)
    {
        if (anim == null || anim.runtimeAnimatorController == null || string.IsNullOrEmpty(name))
            return false;
        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == name)
                return true;
        }
        return false;
    }
}
