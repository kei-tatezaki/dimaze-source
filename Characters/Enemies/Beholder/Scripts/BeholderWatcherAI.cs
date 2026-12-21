using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using DungeonGen;

/// <summary>
/// 見張り（Beholder Watcher）。設計: design/BeholderWatcher_Design.md
///
/// <b>見つけるまでは床すれすれを漂い、見つけたら後ろへ下がりながら浮き上がって、
/// そのままドローンのように追ってくる。</b>
///
/// - 高さは天井が決める。上方向と進行方向の先を測り、収まる高さまで下りる。
///   収まらなければ体を縮める（触手を畳んで通路に入る）。
///   <b>天井の低い通路では剣の間合いまで下りてくる。そこが斬れる窓になる。</b>
/// - 追跡にリーシュは無い。視界に入っているあいだは部屋をまたいででも追う。
///   見失うと最後に見た場所まで行き、しばらく探してから床へ下りて巡回に戻る。
/// - 攻撃は同じ GameObject / 子の <see cref="WizardAttackBase"/>（眼光弾）。
///   ウィザードと同じ呪文モジュールなので「！」警告・奪取・吸収時の中断にそのまま乗る。
/// - 体が壁にめり込まないよう、SolidBody の実寸で水平に押し戻す（NavMeshAgent の
///   radius はナビ用の値で、見た目の体より小さいため）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-44)]
[RequireComponent(typeof(NavMeshAgent))]
public sealed class BeholderWatcherAI : MonoBehaviour, IEnemyAbsorbCancelReceiver
{
    public enum WatcherMode
    {
        /// <summary>未発見。床すれすれを漂う。</summary>
        Skim = 0,
        /// <summary>発見の瞬間。後ろへ下がりながら浮き上がる。</summary>
        Rise = 1,
        /// <summary>追従。間合いを保ちながらどこまでも追う。</summary>
        Chase = 2,
        /// <summary>見失った。最後に見た場所を探す。</summary>
        Search = 3,
    }

    [Header("参照（空なら自動取得）")]
    [SerializeField] NavMeshAgent agent;
    [SerializeField] Health health;
    [SerializeField] Animator animator;
    [SerializeField] EnemyVisionSensor vision;
    [Tooltip("中立/敵対ステータス。未設定なら常に敵対（従来挙動）。")]
    [SerializeField] EnemyStance stance;
    [SerializeField] EnemyCombatVitality combatVitality;
    [Tooltip("体の実寸のコライダー。壁への押し戻しに使う。空なら EnemySolidBody から自動取得。")]
    [SerializeField] CapsuleCollider solidBody;

    [Header("持ち場（未発見のとき）")]
    [Tooltip("護衛対象。WizardEscortSpawner が実行時に差し込む。空ならスポーン地点を持ち場にする。")]
    [SerializeField] Transform anchor;
    [SerializeField, Min(0.5f)] float orbitRadius = 2.6f;
    [Tooltip("持ち場からこれ以上離れたら戻る。※追跡中は無効（リーシュ無しで追う）。")]
    [SerializeField, Min(1f)] float leashRadius = 7f;
    [SerializeField, Min(0.05f)] float driftSpeed = 1.1f;
    [SerializeField, Min(0.05f)] float returnSpeed = 2.6f;
    [SerializeField, Min(0.1f)] float repositionIntervalSeconds = 2.4f;

    [Header("出口の前で待つ")]
    [Tooltip("ON: 部屋に DungeonWatcherPerch があれば、出口側の待機点を持ち場にする。\n"
        + "※浮いて待つのはやめたので、床すれすれで出口の前を漂う形になる。")]
    [SerializeField] bool perchAtRoomExit = true;
    [Tooltip("待機点からこれ以上は離れない（未発見のときだけ）。")]
    [SerializeField, Min(0.5f)] float perchLeashRadius = 4.5f;
    [Tooltip("待機中に横へ動く幅。止まっている的にしないため。")]
    [SerializeField, Min(0f)] float perchStrafeRadius = 1.5f;
    [Tooltip("部屋の壁からこれ以上近づかない（m）。未発見のときだけ効く。")]
    [SerializeField, Min(0f)] float roomWallMargin = 2.6f;
    [SerializeField, Min(0.05f)] float strafeSpeed = 1.4f;

    [Header("追跡")]
    [Tooltip("プレイヤーを追う速さ。プレイヤーは走り 5.8 / スプリント 9.4 m/s。\n"
        + "走りより速く・スプリントより遅い＝じり貧だが、角で視線を切れば振り切れる。")]
    [SerializeField, Min(0.1f)] float chaseSpeed = 7.2f;
    [Tooltip("これより近づかれたら離れる。真下に入らせないための距離。")]
    [SerializeField, Min(0.5f)] float personalSpaceRadius = 4.5f;
    [Tooltip("この距離より遠ければ詰める。")]
    [SerializeField, Min(1f)] float standoffMaxDistance = 8f;
    [Tooltip("下がるときの速さ。追う速さより遅い＝通路に追い詰めれば斬れる。")]
    [SerializeField, Min(0.1f)] float retreatSpeed = 3.4f;
    [SerializeField, Min(0.05f)] float forgetPlayerAfterUnseenSeconds = 4f;
    [Tooltip("見失ってから、最後に見た場所で探しつづける時間。これを過ぎたら床へ下りて巡回に戻る。")]
    [SerializeField, Min(0f)] float searchHoldSeconds = 5f;
    [SerializeField, Min(1f)] float chaseAcceleration = 14f;
    [SerializeField, Min(10f)] float turnSpeedDegrees = 260f;

    [Header("発見（後ろへ下がりながら浮く）")]
    [SerializeField, Min(0.05f)] float riseSeconds = 1.1f;
    [Tooltip("浮き上がりながら後ろへ下がる距離。")]
    [SerializeField, Min(0f)] float riseRetreatDistance = 3.2f;

    [Header("高さ（天井が決める）")]
    [Tooltip("未発見のときの高さ。床すれすれ。")]
    [SerializeField, Min(0f)] float skimBaseOffset = 0.35f;
    [Tooltip("天井が許すなら出したい高さ。剣の届く最高点（ジャンプ斬り 3.2 m）より当たり判定の下端が上になる値。")]
    [SerializeField, Min(0f)] float hoverBaseOffset = 3.7f;
    [Tooltip("体の上端（ルート原点からの高さ・スケール1のとき）。見た目の一番上に合わせる。")]
    [SerializeField] float bodyTopLocal = 3.7f;
    [Tooltip("体の下端（ルート原点からの高さ・スケール1のとき）。ふつう負の値。")]
    [SerializeField] float bodyBottomLocal = -0.2f;
    [Tooltip("天井との隙間。上下のゆらぎぶんも込みで取る。")]
    [SerializeField, Min(0f)] float ceilingClearance = 0.3f;
    [Tooltip("追跡中に床から空けたい高さ。天井が低いとここまで下りてくる。")]
    [SerializeField, Min(0f)] float hoverFloorClearance = 0.9f;
    [Tooltip("巡回中に床から空けたい高さ。")]
    [SerializeField, Min(0f)] float skimFloorClearance = 0.12f;
    [Tooltip("天井が低くて収まらないとき、体をここまで縮める（触手を畳んで通路に入る）。")]
    [SerializeField, Range(0.3f, 1f)] float minSqueezeScale = 0.55f;
    [SerializeField, Min(0.1f)] float ascendSpeed = 3.2f;
    [SerializeField, Min(0.1f)] float descendSpeed = 6.5f;
    [Tooltip("上を測る距離。")]
    [SerializeField, Min(2f)] float ceilingProbeDistance = 20f;
    [Tooltip("進行方向のどれだけ先まで天井を測るか（秒）。通路に入る前に下がり始めるために要る。")]
    [SerializeField, Min(0f)] float ceilingLookAheadSeconds = 0.9f;
    [SerializeField, Min(0f)] float ceilingLookAheadMaxMeters = 7f;
    [Tooltip("天井を測り直す間隔（秒）。")]
    [SerializeField, Min(0.01f)] float ceilingProbeInterval = 0.05f;
    [Tooltip("体の横幅の半分。上を測る光線を広げる幅。")]
    [SerializeField, Min(0.1f)] float bodyProbeRadius = 1.2f;
    [SerializeField, Min(0.01f)] float squeezeSmoothTime = 0.22f;
    [Tooltip("天井が一度低くなったら、高くなってもこの秒数は低いものとして扱う。つららの間を抜けるたびに上下しないため。")]
    [SerializeField, Min(0f)] float ceilingReleaseDelay = 0.7f;
    [Tooltip("天井が高くなったとき、想定の天井を上げていく速さ（m/s）。")]
    [SerializeField, Min(0.1f)] float ceilingReleaseSpeed = 1.6f;
    [Tooltip("真上の天井に食い込みそうなとき押し下げる最大速度（m/s）。瞬間移動に見えないよう一瞬で詰めない。")]
    [SerializeField, Min(0.5f)] float ceilingCapCorrectSpeed = 7f;


    [Header("上下のゆらぎ")]
    [Tooltip("上下にゆらす見た目の子（モデル）。当たり判定はゆらさない。")]
    [SerializeField] Transform bobTarget;
    [SerializeField, Min(0f)] float bobAmplitude = 0.16f;
    [SerializeField, Min(0.01f)] float bobPeriodSeconds = 2.6f;
    [Tooltip("速く動いているときはゆらぎを抑える（0=抑えない）。")]
    [SerializeField, Range(0f, 1f)] float bobSpeedDamping = 0.7f;

    [Header("ドローンらしさ（傾き）")]
    [Tooltip("体を傾ける中継ノード。体の中心を軸に回すために、Visual の親へ置く。空なら傾けない。")]
    [SerializeField] Transform tiltTarget;
    [Tooltip("横向きの加速度 1 m/s^2 あたり何度バンクするか。")]
    [SerializeField, Min(0f)] float bankPerLateralAcceleration = 1.8f;
    [Tooltip("横向きの速度 1 m/s あたり何度バンクするか（定常旋回でも傾けるため）。")]
    [SerializeField, Min(0f)] float bankPerLateralSpeed = 2.2f;
    [SerializeField, Range(0f, 60f)] float maxBankDegrees = 26f;
    [Tooltip("前後の加速度 1 m/s^2 あたり何度お辞儀するか。")]
    [SerializeField, Min(0f)] float pitchPerForwardAcceleration = 1.1f;
    [SerializeField, Range(0f, 45f)] float maxAccelerationPitchDegrees = 16f;
    [SerializeField, Min(0.01f)] float tiltSmoothTime = 0.16f;
    [SerializeField, Min(0.01f)] float accelerationSmoothTime = 0.12f;

    [Header("注視（目でプレイヤーを追う）")]
    [Tooltip("プレイヤーの方へ体を傾けて見下ろす強さ。0 で無効。")]
    [SerializeField, Range(0f, 1f)] float gazeWeight = 0.85f;
    [SerializeField, Range(0f, 80f)] float gazeMaxDownDegrees = 52f;
    [SerializeField, Range(0f, 45f)] float gazeMaxUpDegrees = 18f;
    [Tooltip("プレイヤーのどのあたりを見るか（足元からの高さ）。")]
    [SerializeField] float gazeTargetHeight = 1.1f;

    [Header("攻撃（眼光弾）")]
    [SerializeField] bool enableAttacks = true;
    [Tooltip("弾の出る位置（目）。")]
    [SerializeField] Transform castOrigin;
    [Tooltip("目の骨。castOrigin を毎フレーム『目の真ん前』へ置くのに使う。")]
    [SerializeField] Transform eyeBone;
    [Tooltip("体の中心の骨。目の骨からこれを引いた向きを『目の向き』とする。")]
    [SerializeField] Transform bodyBone;
    [Tooltip("目の表面から前へどれだけ離して溜めるか（m）。")]
    [SerializeField, Min(0f)] float muzzleForwardFromEye = 1.2f;
    [Tooltip("空なら自分と子から自動収集。")]
    [SerializeField] WizardAttackBase[] attacks;
    [Tooltip("見つけてから最初の1発までの間。浮き上がりきるまでは撃たない。")]
    [SerializeField, Min(0f)] float firstAttackDelaySeconds = 1.2f;
    [SerializeField, Min(0f)] float globalAttackGapSeconds = 0.8f;
    [Tooltip("吸収されたあとの隙。短いと『奪った直後に撃ち返される』ので、奪った光線を構える間が無い。")]
    [SerializeField, Min(0f)] float absorbedGapSeconds = 2.4f;
    [SerializeField, Range(1f, 90f)] float attackMaxFacingDeltaDegrees = 30f;

    [Header("壁への押し戻し")]
    [Tooltip("ON: SolidBody の実寸で壁との重なりを測り、水平に押し戻す。\n"
        + "NavMeshAgent.radius はナビ用の小さい値なので、これが無いと通路の角で体が壁を抜ける。")]
    [SerializeField] bool resolveWallPenetration = true;
    [SerializeField, Min(0.1f)] float wallPushSpeed = 6f;

    [Header("緩急 ― 泳ぐように進む")]
    [Tooltip("追跡中の一漕ぎの長さ（秒）。短く漕いで長く滑る ―― クラゲやイカの推進。\n一定速度で滑るとドローン（機械）に見える。")]
    [SerializeField, Min(0.1f)] float strokePeriodSeconds = 0.9f;
    [Tooltip("巡回中の一漕ぎ。ゆったり。")]
    [SerializeField, Min(0.1f)] float idleStrokePeriodSeconds = 1.9f;
    [Tooltip("一漕ぎのうち『漕ぐ』割合。残りは滑る。")]
    [SerializeField, Range(0.05f, 0.8f)] float strokePushFraction = 0.35f;
    [Tooltip("滑っているときの速さ倍率。")]
    [SerializeField, Range(0.1f, 1f)] float strokeGlideMultiplier = 0.7f;
    [Tooltip("漕いだ瞬間の速さ倍率。既定（0.7 / 2.1 / 0.35）で平均がほぼ 1 倍 ―― 追跡の平均は chaseSpeed のまま。")]
    [SerializeField, Range(1f, 4f)] float strokePeakMultiplier = 2.1f;
    [SerializeField, Min(1f)] float strokeAcceleration = 60f;
    [Tooltip("漕ぐたびに体が持ち上がる量（見た目）。")]
    [SerializeField, Min(0f)] float strokeBobLift = 0.12f;

    [Header("緩急 ― 間合いの中の突進")]
    [SerializeField] bool enableDarts = true;
    [Tooltip("突進と突進のあいだ（秒）。この間はほとんど動かず漂う ―― 『緩』。")]
    [SerializeField] Vector2 dartIntervalRange = new Vector2(1.3f, 2.6f);
    [Tooltip("溜め（行く方向と逆へのけぞって息を吸う）。短すぎると読めず、長すぎると間延びする。")]
    [SerializeField, Min(0.05f)] float dartWindupSeconds = 0.34f;
    [SerializeField, Min(0f)] float windupLeanDegrees = 14f;
    [SerializeField, Min(1f)] float dartSpeed = 13f;
    [SerializeField, Min(1f)] float dartAcceleration = 70f;
    [SerializeField] Vector2 dartDistanceRange = new Vector2(3.2f, 5.5f);
    [SerializeField, Min(0.1f)] float dartMaxSeconds = 0.6f;
    [Tooltip("目的地のこの手前で突進をやめ、残りは惰性で滑り込む。")]
    [SerializeField, Min(0.1f)] float dartBrakeDistance = 2.2f;
    [SerializeField, Min(1f)] float dartBrakeAcceleration = 38f;
    [Tooltip("突進の直後は撃たない。動いた直後に弾が来ると、どこから来たか読めない。")]
    [SerializeField, Min(0f)] float dartNoAttackWindowSeconds = 0.45f;
    [Tooltip("突進しないときに漂う幅。")]
    [SerializeField, Min(0f)] float hoverDriftRadius = 1.6f;

    [Header("発見の間")]
    [Tooltip("見つけてから叫んで跳ね上がるまでの『気づき』の硬直。ここが無いと発見が読めない。")]
    [SerializeField, Min(0f)] float noticeFreezeSeconds = 0.38f;
    [SerializeField, Min(10f)] float noticeTurnSpeedDegrees = 900f;
    [Tooltip("跳ね上がる初速（m/s）。ばねと合わせて、目標の高さを少し行き過ぎて戻る。")]
    [SerializeField, Min(0f)] float riseKickSpeed = 7f;
    [SerializeField, Min(0f)] float discoveryCameraShake = 0.1f;

    [Header("高さのばね")]
    [SerializeField, Min(1f)] float heightSpringStiffness = 38f;
    [Tooltip("1 未満で行き過ぎて戻る。0.5 前後が『ふわっと止まる』。")]
    [SerializeField, Range(0.1f, 1.5f)] float heightSpringDamping = 0.55f;

    [Header("反動・怯み")]
    [SerializeField] float fireRecoilPitchDegrees = -16f;
    [SerializeField, Min(0f)] float fireRecoilMeters = 0.3f;
    [SerializeField, Min(0f)] float hurtFlinchDegrees = 12f;
    [SerializeField, Min(0f)] float hurtKnockbackMeters = 0.35f;
    [SerializeField, Min(0f)] float hurtFlinchSeconds = 0.22f;
    [Tooltip("傾きの揺れ戻しのばね。低いほどぶるんと揺れる。")]
    [SerializeField, Range(0.05f, 1f)] float kickDamping = 0.28f;
    [SerializeField, Min(1f)] float kickStiffness = 140f;


    [Header("墜落（死んだとき）")]
    [SerializeField, Min(0.05f)] float deathFallSeconds = 0.4f;
    [SerializeField] AudioClip deathFallImpactClip;
    [SerializeField, Range(0f, 1f)] float deathFallImpactVolume = 0.9f;
    [SerializeField, Min(0f)] float deathFallCameraShake = 0.14f;

    [Header("Animator")]
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMoveBoolParam = "Move";
    [SerializeField] string animatorAlertBoolParam = "Alert";
    [SerializeField] string animatorSenseTriggerName = "Sense";
    [SerializeField, Min(0f)] float animatorSpeedScale = 1f;
    [SerializeField, Min(0f)] float animatorSpeedSmoothing = 10f;

    [SerializeField] string playerTag = "Player";

    Transform _player;
    Vector3 _homeXZ;
    float _nextReposition;
    float _lastSeenTime = -999f;
    float _bobPhase;
    Vector3 _bobBaseLocalPos;
    bool _hasBobBase;

    WatcherMode _mode = WatcherMode.Skim;
    float _riseEndTime;
    Vector3 _lastKnownPlayerPos;
    bool _hasLastKnown;
    float _searchUntil;

    float _currentOffset;
    float _squeezeScale = 1f;
    float _squeezeVelocity;
    float _nextCeilingProbe;
    float _ceilingHeadroom = 99f;   // 高さを決めるのに使う天井（先読み込み・なまし済み）
    float _headroomHere = 99f;      // 真上の天井（食い込み防止用・なまし済み）
    float _rawHeadroomPlan = 99f;
    float _rawHeadroomHere = 99f;
    float _planHoldUntil;
    float _hereHoldUntil;
    float _targetOffset;
    float _offsetVel;

    enum DartState { None, Windup, Dash }
    DartState _dartState;
    float _dartStateEnd;
    Vector3 _dartTarget;
    Vector3 _dartDir;
    float _nextDartTime;
    float _noAttackUntil;
    float _flinchUntil;
    float _brakeUntil;

    float _strokePhase;
    float _strokeSpeed;
    float _strokeBaseSpeed;

    float _riseStartTime;
    bool _popped;

    float _kickPitch, _kickPitchVel, _kickRoll, _kickRollVel;
    float _nextGlanceTime, _glanceUntil;
    Vector3 _glanceDir;


    Vector3 _prevVelocity;
    Vector3 _smoothedAcceleration;
    Vector3 _accelerationVelocity;
    float _roll, _rollVelocity;
    float _pitch, _pitchVelocity;

    bool _perchTried;
    bool _hasPerch;
    DungeonWatcherPerch _claimedPerch;

    /// <summary>
    /// 待機点の取り合い防止。同じ部屋に見張りが2体以上いると、全員が同じ「出口側」を選んで重なる。
    /// </summary>
    static readonly System.Collections.Generic.Dictionary<DungeonWatcherPerch, BeholderWatcherAI> s_perchClaims =
        new System.Collections.Generic.Dictionary<DungeonWatcherPerch, BeholderWatcherAI>();

    static readonly RaycastHit[] s_upHits = new RaycastHit[16];
    static readonly Collider[] s_overlapBuf = new Collider[24];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPerchClaims() => s_perchClaims.Clear();

    static bool IsPerchTakenByOther(DungeonWatcherPerch perch, BeholderWatcherAI self)
    {
        if (perch == null || !s_perchClaims.TryGetValue(perch, out BeholderWatcherAI owner))
            return false;
        if (owner == null || owner == self || !owner.isActiveAndEnabled)
            return false;
        return owner.health == null || !owner.health.IsDead;
    }

    void ReleasePerchClaim()
    {
        if (_claimedPerch != null
            && s_perchClaims.TryGetValue(_claimedPerch, out BeholderWatcherAI owner)
            && owner == this)
            s_perchClaims.Remove(_claimedPerch);
        _claimedPerch = null;
    }

    bool _hasRoomBounds;
    Bounds _roomBounds;

    WizardAttackContext _attackContext;
    WizardAttackBase _activeAttack;
    Coroutine _attackRoutine;
    float _nextAttackTime;

    bool _falling;
    bool _fallen;

    float _animSpeedSmoothed;
    int _animSpeedId, _animMoveId, _animAlertId, _animSenseId;
    bool _hasSpeed, _hasMove, _hasAlert, _hasSense;

    /// <summary>まだ墜ちていない（生きて浮いている）あいだ true。</summary>
    public bool IsAirborne => !_falling && !_fallen && (health == null || !health.IsDead);

    /// <summary>今の飛行高度（NavMeshAgent.baseOffset）。</summary>
    public float CurrentHoverOffset => _currentOffset;

    /// <summary>体の下端のワールド高さ。剣が届くかどうかはこれで決まる。</summary>
    public float BodyBottomWorldY => transform.position.y + bodyBottomLocal * _squeezeScale;

    /// <summary>天井に合わせて縮んでいる度合い（1 = 縮んでいない）。</summary>
    public float SqueezeScale => _squeezeScale;

    public WatcherMode Mode => _mode;

    // 演出（音・肉の揺れ・ヌメリ）が拾う出来事。AI は見た目を知らないままにしておく。
    public event System.Action NoticeStarted;
    public event System.Action Discovered;
    public event System.Action AttackStarted;
    public event System.Action DartLanded;
    public event System.Action<Vector3> DartWindup;
    public event System.Action<Vector3> DartLaunched;
    public event System.Action<Vector3> BoltFired;
    /// <summary>被弾。引数は（撃たれた側→自分 の水平の向き, ダメージ）。</summary>
    public event System.Action<Vector3, float> Hurt;

    /// <summary>今の漕ぎの強さ（0〜1）。肉の伸び縮みがこれに合わせる。</summary>
    public float StrokePush { get; private set; }
    public bool IsDarting => _dartState == DartState.Dash;
    public bool IsWindingUp => _dartState == DartState.Windup;
    public bool IsCharging => _attackRoutine != null;


    public void SetAnchor(Transform value) => anchor = value;

    /// <summary>
    /// 持ち場を別の部屋へ移す（2026-10-18・3 層の徘徊。<see cref="WatcherRoomPatrol"/> が呼ぶ）。
    /// 未発見（Skim）のときだけ効く。止まり木は手放す。持ち場から遠いので、いつもの「持ち場へ戻る」で移っていく。
    /// </summary>
    public bool SetPatrolHome(Vector3 worldPos, Bounds roomWorldBounds)
    {
        if (_mode != WatcherMode.Skim)
            return false;
        if (_hasPerch)
        {
            ReleasePerchClaim();
            _hasPerch = false;
        }
        _homeXZ = new Vector3(worldPos.x, 0f, worldPos.z);
        _roomBounds = MeasureRoomInterior(roomWorldBounds);
        _hasRoomBounds = true;
        _nextReposition = 0f;
        return true;
    }

    void Awake()
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (health == null) health = GetComponent<Health>();
        if (animator == null) animator = GetComponentInChildren<Animator>(true);
        if (vision == null) vision = GetComponent<EnemyVisionSensor>();
        if (stance == null)
            stance = EnemyStance.ResolveIn(this);
        if (combatVitality == null) combatVitality = GetComponent<EnemyCombatVitality>();

        if (solidBody == null)
        {
            EnemySolidBody sb = GetComponentInChildren<EnemySolidBody>(true);
            if (sb != null) solidBody = sb.GetComponent<CapsuleCollider>();
        }

        if (attacks == null || attacks.Length == 0)
            attacks = GetComponentsInChildren<WizardAttackBase>(true);

        _currentOffset = skimBaseOffset;
        if (agent != null)
        {
            agent.baseOffset = _currentOffset;
            agent.updateRotation = false;
            agent.acceleration = Mathf.Max(agent.acceleration, chaseAcceleration);
        }

        _homeXZ = new Vector3(transform.position.x, 0f, transform.position.z);
        _bobPhase = Random.value * Mathf.PI * 2f;

        _attackContext = new WizardAttackContext
        {
            Self = transform,
            Agent = agent,
            Health = health,
            Vitality = combatVitality,
            Animator = animator,
            CastOrigin = castOrigin,
            AngularSpeed = 540f,
            PlayerTag = playerTag,
        };

        CacheAnimatorParameters();
        if (attacks != null)
        {
            for (int i = 0; i < attacks.Length; i++)
            {
                if (attacks[i] is WizardFireBoltAttack bolt)
                {
                    bolt.Fired -= OnBoltFired;
                    bolt.Fired += OnBoltFired;
                }
            }
        }

    }

    void OnEnable()
    {
        if (health != null)
        {
            health.OnDeath.RemoveListener(HandleDeath);
            health.OnDeath.AddListener(HandleDeath);
            health.DamageApplied -= OnDamageApplied;
            health.DamageApplied += OnDamageApplied;
        }
    }

    void OnDisable()
    {
        if (health != null)
        {
            health.OnDeath.RemoveListener(HandleDeath);
            health.DamageApplied -= OnDamageApplied;
        }
        ReleasePerchClaim();
    }

    void Start()
    {
        if (bobTarget != null)
        {
            _bobBaseLocalPos = bobTarget.localPosition;
            _hasBobBase = true;
        }
    }

    /// <summary>鍵持ちを見せるカメラの間は動かない。false で前の動き。</summary>
    public static bool HoldStillDuringKeyReveal = true;

    void Update()
    {
        if (SceneTravelCombatSuspend.IsActive)
            return;

        if (_falling || _fallen)
            return;

        if (agent == null || !agent.isActiveAndEnabled)
            return;

        if (health != null && health.IsDead)
        {
            StopAgent();
            DriveAnimator(0f, false, false);
            return;
        }

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
        {
            CancelDart(false);
            StopAgent();
            DriveAnimator(0f, false, false);
            return;
        }

        // 鍵持ちを見せるカメラの間は、その場で浮いたまま待つ（2026-11-16）。
        // 動いていると、カメラへ向かって飛んで来て画面いっぱいになることがあった。
        if (HoldStillDuringKeyReveal && KeyRevealShot.IsPlaying)
        {
            CancelDart(false);
            StopAgent();
            DriveAnimator(0f, false, false);
            return;
        }

        if (!agent.isOnNavMesh)
        {
            if (!NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, Mathf.Max(leashRadius, 12f), 48f))
            {
                DriveAnimator(0f, false, false);
                return;
            }
        }

        if (perchAtRoomExit && !_perchTried)
            TryResolvePerch();

        // 中立のあいだはプレイヤーを見ても敵として扱わない。
        bool sees = EnemyStance.EvaluateEngage(stance, vision);
        if (sees)
        {
            _lastSeenTime = Time.time;
            if (_player == null)
            {
                GameObject p = GameObject.FindGameObjectWithTag(playerTag);
                if (p != null) _player = p.transform;
            }
            if (_player != null)
            {
                _lastKnownPlayerPos = _player.position;
                _hasLastKnown = true;
            }
        }

        bool alert = Time.time - _lastSeenTime <= forgetPlayerAfterUnseenSeconds && _player != null;

        UpdateMode(alert);
        UpdateHeight();
        TickStroke();

        // 各状態が『このフレームの基準の速さ』を入れる。0 のままなら漕ぎで速さを決めない。
        _strokeBaseSpeed = 0f;
        switch (_mode)
        {
            case WatcherMode.Rise: TickRise(); break;
            case WatcherMode.Chase: TickChase(sees); break;
            case WatcherMode.Search: TickSearch(); break;
            default: TickIdleDrift(); break;
        }

        if (_strokeBaseSpeed > 0f)
            ApplyStrokeSpeed(_strokeBaseSpeed);

        if (resolveWallPenetration)
            ResolveWallPenetration();

        float planar = new Vector3(agent.velocity.x, 0f, agent.velocity.z).magnitude;
        DriveAnimator(planar, planar > 0.05f, _mode != WatcherMode.Skim);
    }

    // ------------------------------------------------------------------
    // 状態
    // ------------------------------------------------------------------

    void UpdateMode(bool alert)
    {
        switch (_mode)
        {
            case WatcherMode.Skim:
                if (alert)
                    BeginNotice();
                break;

            case WatcherMode.Rise:
                if (!_popped)
                    break;
                if (!alert)
                    EnterSearch();
                else if (Time.time >= _riseEndTime)
                {
                    _mode = WatcherMode.Chase;
                    _nextReposition = 0f;
                    _nextDartTime = Time.time + Random.Range(0.4f, 1.0f);
                }
                break;

            case WatcherMode.Chase:
                if (!alert)
                {
                    CancelDart(false);
                    EnterSearch();
                }
                break;

            case WatcherMode.Search:
                if (alert)
                {
                    _mode = WatcherMode.Chase;
                    _nextDartTime = Time.time + 0.6f;
                }
                else if (Time.time >= _searchUntil)
                {
                    // 諦めた。今いる場所を新しい持ち場にして、床へ下りる。
                    _mode = WatcherMode.Skim;
                    _homeXZ = new Vector3(transform.position.x, 0f, transform.position.z);
                    _hasLastKnown = false;
                    _nextReposition = 0f;
                }
                break;
        }
    }

    void EnterSearch()
    {
        _mode = WatcherMode.Search;
        _searchUntil = Time.time + searchHoldSeconds;
    }

    /// <summary>
    /// 見つけた瞬間。まず止まって目を向ける（気づき）→ noticeFreezeSeconds 後に叫んで跳ね上がる。
    /// いきなり浮くと『何が起きたか』が読めない。止まる → 弾ける の落差が緩急になる。
    /// </summary>
    void BeginNotice()
    {
        if (_hasSense && animator != null)
            animator.SetTrigger(_animSenseId);

        _mode = WatcherMode.Rise;
        _riseStartTime = Time.time;
        _popped = false;
        _riseEndTime = Time.time + noticeFreezeSeconds + riseSeconds;
        _nextAttackTime = Mathf.Max(_nextAttackTime, _riseEndTime + Mathf.Max(0f, firstAttackDelaySeconds - riseSeconds));
        StopAgent();
        NoticeStarted?.Invoke();
    }

    void StartRiseRetreat()
    {
        if (_player == null || riseRetreatDistance <= 0.01f)
            return;

        Vector3 away = transform.position - _player.position;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-4f)
            away = -transform.forward;
        away.Normalize();

        Vector3 candidate = transform.position + away * riseRetreatDistance;
        if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, riseRetreatDistance + _currentOffset + 2f, NavMesh.AllAreas))
        {
            agent.isStopped = false;
            agent.speed = retreatSpeed;
            agent.SetDestination(hit.position);
        }
    }

    void TickRise()
    {
        if (_player != null)
            FaceTarget(_player.position, noticeTurnSpeedDegrees);

        if (!_popped)
        {
            if (Time.time - _riseStartTime < noticeFreezeSeconds)
                return;

            // 弾ける。叫び・のけぞり・跳ね上がりを同じフレームに集める。
            _popped = true;
            _offsetVel += riseKickSpeed;
            KickTilt(-22f, 0f);
            StartRiseRetreat();
            if (discoveryCameraShake > 0f && _player != null
                && (_player.position - transform.position).sqrMagnitude < 20f * 20f)
                GameplayCameraShake.Impulse(discoveryCameraShake, 0.3f);
            Discovered?.Invoke();
            return;
        }

        _strokeBaseSpeed = retreatSpeed * 1.5f;
        if (agent.isOnNavMesh && !agent.pathPending && agent.hasPath
            && agent.remainingDistance <= agent.stoppingDistance + 0.2f)
            StopAgent();
    }

    void TickChase(bool seesPlayer)
    {
        if (_player == null)
            return;

        // 詠唱中は向きも足も呪文側が握る。
        if (_attackRoutine != null)
            return;

        if (_dartState != DartState.None)
        {
            TickDart();
            return;
        }

        FaceTarget(_player.position);

        Vector3 toPlayer = _player.position - transform.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;

        // 怯んでいるあいだは撃たない・動かない（揺れだけ）。斬った手応えの間。
        if (Time.time < _flinchUntil)
            return;

        if (seesPlayer && Time.time >= _noAttackUntil && TryStartAttack(dist))
            return;

        if (dist < personalSpaceRadius)
        {
            // 真下に入らせない。プレイヤーから遠い側へ、ゆっくり下がる。
            Vector3 away = dist > 0.01f ? -toPlayer / dist : -transform.forward;
            Vector3 candidate = transform.position + away * 2.4f;
            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, _currentOffset + 3f, NavMesh.AllAreas))
            {
                agent.isStopped = false;
                agent.SetDestination(hit.position);
            }
            _strokeBaseSpeed = retreatSpeed;
            return;
        }

        if (dist > standoffMaxDistance)
        {
            // 詰める。漕いでは滑るを繰り返して迫ってくる。
            agent.isStopped = false;
            agent.SetDestination(_player.position);
            _strokeBaseSpeed = chaseSpeed;
            return;
        }

        // 間合いの中: ほとんど動かず漂い、ときどき横へ突進する（緩 → 急）。
        if (enableDarts && seesPlayer && Time.time >= _nextDartTime && TryBeginDart(toPlayer, dist))
            return;

        if (Time.time >= _nextReposition)
        {
            _nextReposition = Time.time + Random.Range(0.9f, 1.8f);
            Vector2 r = Random.insideUnitCircle * hoverDriftRadius;
            Vector3 candidate = transform.position + new Vector3(r.x, 0f, r.y);
            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, _currentOffset + 2f, NavMesh.AllAreas))
            {
                agent.isStopped = false;
                agent.SetDestination(hit.position);
            }
        }
        _strokeBaseSpeed = strafeSpeed;
    }

    // ------------------------------------------------------------------
    // 突進（溜め → 高速 → 惰性で滑り込む）
    // ------------------------------------------------------------------

    bool TryBeginDart(Vector3 toPlayer, float dist)
    {
        if (_player == null || dist < 0.01f)
            return false;

        Vector3 center = _player.position;
        Vector3 fromPlayer = -toPlayer / dist;
        Vector3 selfFloor = transform.position - Vector3.up * agent.baseOffset;
        float radius = Mathf.Clamp(dist, personalSpaceRadius + 0.6f, standoffMaxDistance - 0.3f);

        for (int i = 0; i < 6; i++)
        {
            float side = Random.value < 0.5f ? -1f : 1f;
            float travel = Random.Range(dartDistanceRange.x, Mathf.Max(dartDistanceRange.x, dartDistanceRange.y));
            float angle = travel / Mathf.Max(1f, radius) * side * Mathf.Rad2Deg;
            float r = Mathf.Clamp(radius + Random.Range(-1.2f, 1.2f), personalSpaceRadius + 0.6f, standoffMaxDistance - 0.3f);
            Vector3 dirFromPlayer = Quaternion.AngleAxis(angle, Vector3.up) * fromPlayer;
            Vector3 candidate = center + dirFromPlayer * r;
            candidate.y = selfFloor.y;

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, _currentOffset + 2f, NavMesh.AllAreas))
                continue;
            // 壁の向こうへ回り込む突進はしない（直線で行ける所だけ）。
            if (NavMesh.Raycast(selfFloor, hit.position, out NavMeshHit _, NavMesh.AllAreas))
                continue;

            Vector3 d = hit.position - selfFloor;
            d.y = 0f;
            if (d.sqrMagnitude < 1f)
                continue;

            _dartTarget = hit.position;
            _dartDir = d.normalized;
            _dartState = DartState.Windup;
            _dartStateEnd = Time.time + dartWindupSeconds;
            StopAgent();
            DartWindup?.Invoke(_dartDir);
            return true;
        }

        _nextDartTime = Time.time + 0.5f;
        return false;
    }

    void TickDart()
    {
        if (_player != null)
            FaceTarget(_player.position);

        if (_dartState == DartState.Windup)
        {
            if (Time.time < _dartStateEnd)
                return;

            _dartState = DartState.Dash;
            _dartStateEnd = Time.time + dartMaxSeconds;
            agent.isStopped = false;
            agent.autoBraking = false;
            agent.speed = dartSpeed;
            agent.acceleration = dartAcceleration;
            agent.SetDestination(_dartTarget);
            DartLaunched?.Invoke(_dartDir);
            return;
        }

        bool nearEnd = !agent.pathPending && agent.hasPath && agent.remainingDistance <= dartBrakeDistance;
        if (nearEnd || Time.time >= _dartStateEnd)
            EndDart(true);
    }

    /// <summary>突進を終える。残りは惰性で滑らせて止める（急 → 緩）。</summary>
    void EndDart(bool landed)
    {
        if (_dartState == DartState.None)
            return;

        bool wasDashing = _dartState == DartState.Dash;
        _dartState = DartState.None;

        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.autoBraking = true;
            if (wasDashing && agent.isOnNavMesh)
            {
                agent.acceleration = dartBrakeAcceleration;
                agent.SetDestination(_dartTarget);
                agent.speed = strafeSpeed;
                _brakeUntil = Time.time + 0.35f;
            }
            else
            {
                agent.acceleration = strokeAcceleration;
            }
        }

        Vector3 v = agent != null ? agent.velocity : Vector3.zero;
        v.y = 0f;
        _strokeSpeed = v.magnitude;
        _nextDartTime = Time.time + Random.Range(dartIntervalRange.x, Mathf.Max(dartIntervalRange.x, dartIntervalRange.y));
        _noAttackUntil = Time.time + dartNoAttackWindowSeconds;
        _nextReposition = Time.time + 0.7f;

        if (landed && wasDashing)
            DartLanded?.Invoke();
    }

    void CancelDart(bool landed)
    {
        if (_dartState != DartState.None)
            EndDart(landed);
    }

    // ------------------------------------------------------------------
    // 漕ぎ（短く漕いで長く滑る）
    // ------------------------------------------------------------------

    void TickStroke()
    {
        float period;
        switch (_mode)
        {
            case WatcherMode.Rise: period = _popped ? strokePeriodSeconds * 0.6f : 0f; break;
            case WatcherMode.Chase: period = strokePeriodSeconds; break;
            case WatcherMode.Search: period = strokePeriodSeconds * 1.2f; break;
            default: period = idleStrokePeriodSeconds; break;
        }

        if (period <= 0f || _dartState != DartState.None || _attackRoutine != null)
        {
            // 気づき・突進・詠唱のあいだは漕がない。
            StrokePush = Mathf.MoveTowards(StrokePush, 0f, Time.deltaTime * 6f);
            return;
        }

        _strokePhase += Time.deltaTime / period;
        if (_strokePhase >= 1f)
            _strokePhase -= Mathf.Floor(_strokePhase);

        float p = _strokePhase;
        StrokePush = p < strokePushFraction ? Mathf.Sin(Mathf.PI * p / strokePushFraction) : 0f;
    }

    void ApplyStrokeSpeed(float baseSpeed)
    {
        if (Time.time < _brakeUntil || !agent.isOnNavMesh || agent.isStopped)
            return;

        float target = baseSpeed * Mathf.Lerp(strokeGlideMultiplier, strokePeakMultiplier, StrokePush);
        // 漕ぐ瞬間は一気に、滑るときはゆっくり落ちる ―― この非対称が『泳いでいる』に見える。
        float tau = target > _strokeSpeed ? 0.06f : 0.3f;
        _strokeSpeed = Mathf.Lerp(_strokeSpeed, target, 1f - Mathf.Exp(-Time.deltaTime / tau));

        if (agent.hasPath && !agent.pathPending)
        {
            float remain = agent.remainingDistance;
            if (remain < 2.5f)
                _strokeSpeed = Mathf.Min(_strokeSpeed, Mathf.Max(0.8f, remain * 2.6f));
        }

        agent.speed = Mathf.Max(0.1f, _strokeSpeed);
        agent.acceleration = strokeAcceleration;
    }

    // ------------------------------------------------------------------
    // 被弾・発射の反動
    // ------------------------------------------------------------------

    void OnDamageApplied(float amount, DamageHitContext ctx)
    {
        if (amount <= 0f || _falling || _fallen || (health != null && health.IsDead))
            return;

        Vector3 from;
        if (ctx.WorldHitPoint.HasValue)
            from = ctx.WorldHitPoint.Value;
        else if (ctx.DamageSource != null)
            from = ctx.DamageSource.position;
        else
            from = transform.position + transform.forward;

        Vector3 dir = transform.position - from;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f)
            dir = -transform.forward;
        dir.Normalize();

        bool dot = ctx.IsDamageOverTime;
        Vector3 local = transform.InverseTransformDirection(dir);
        float strength = dot ? 0.3f : 1f;
        KickTilt(local.z * hurtFlinchDegrees * strength, -local.x * hurtFlinchDegrees * strength);

        if (!dot)
        {
            if (hurtKnockbackMeters > 0f && _attackRoutine == null && agent != null
                && agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.Move(dir * hurtKnockbackMeters);

            if (_dartState == DartState.Windup)
                CancelDart(false);

            _flinchUntil = Time.time + hurtFlinchSeconds;
        }

        Hurt?.Invoke(dir, amount);
    }

    void OnBoltFired(Vector3 aim)
    {
        KickTilt(fireRecoilPitchDegrees, 0f);

        Vector3 back = -aim;
        back.y = 0f;
        if (fireRecoilMeters > 0f && back.sqrMagnitude > 1e-4f && agent != null
            && agent.isActiveAndEnabled && agent.isOnNavMesh)
            agent.Move(back.normalized * fireRecoilMeters);

        BoltFired?.Invoke(aim);
    }

    /// <summary>傾きに衝撃を入れる（度で指定）。ばねで揺れながら戻る。</summary>
    void KickTilt(float pitchDegrees, float rollDegrees)
    {
        float s = Mathf.Sqrt(kickStiffness) * 1.35f;
        _kickPitchVel += pitchDegrees * s;
        _kickRollVel += rollDegrees * s;
    }

    void TickSearch()
    {
        if (!_hasLastKnown)
        {
            StopAgent();
            return;
        }

        Vector3 selfXZ = new Vector3(transform.position.x, 0f, transform.position.z);
        Vector3 targetXZ = new Vector3(_lastKnownPlayerPos.x, 0f, _lastKnownPlayerPos.z);

        if ((selfXZ - targetXZ).sqrMagnitude > 2.2f * 2.2f)
        {
            if (NavMesh.SamplePosition(_lastKnownPlayerPos, out NavMeshHit hit, _currentOffset + 3f, NavMesh.AllAreas))
            {
                agent.isStopped = false;
                agent.SetDestination(hit.position);
            }
            FaceTarget(_lastKnownPlayerPos);
            _strokeBaseSpeed = chaseSpeed * 0.7f;
            return;
        }

        // 着いた。その場で、ひくつくように見回す。
        StopAgent();
        if (Time.time >= _nextGlanceTime)
        {
            _nextGlanceTime = Time.time + Random.Range(0.7f, 1.4f);
            _glanceUntil = Time.time + 0.5f;
            _glanceDir = Quaternion.Euler(0f, Random.Range(-150f, 150f), 0f) * transform.forward;
        }
        if (Time.time < _glanceUntil)
            FaceDirection(_glanceDir, 480f);
    }

    void TickIdleDrift()
    {
        Vector3 home = ResolveHome();
        Vector3 selfXZ = new Vector3(transform.position.x, 0f, transform.position.z);
        float leash = ResolveLeash();
        _strokeBaseSpeed = driftSpeed;

        // ときどきひくっと別の方を見る（生き物の落ち着きのなさ）。
        if (Time.time >= _nextGlanceTime)
        {
            _nextGlanceTime = Time.time + Random.Range(2.5f, 6f);
            _glanceUntil = Time.time + Random.Range(0.5f, 0.9f);
            _glanceDir = Quaternion.Euler(0f, Random.Range(-120f, 120f), 0f) * transform.forward;
        }

        Vector3 planarVel = agent.velocity;
        planarVel.y = 0f;
        if (Time.time < _glanceUntil)
            FaceDirection(_glanceDir, 420f);
        else if (planarVel.sqrMagnitude > 0.04f)
            FaceDirection(planarVel);

        bool tooFar = (selfXZ - home).sqrMagnitude > leash * leash;
        if (tooFar)
        {
            agent.isStopped = false;
            _strokeBaseSpeed = returnSpeed;
            if (NavMesh.SamplePosition(new Vector3(home.x, transform.position.y, home.z),
                                       out NavMeshHit backHit, leash + _currentOffset + 2f, NavMesh.AllAreas))
                agent.SetDestination(ClampDestination(backHit.position));
            return;
        }

        if (Time.time < _nextReposition)
            return;
        _nextReposition = Time.time + repositionIntervalSeconds;

        float radius = _hasPerch ? Mathf.Max(0.5f, perchStrafeRadius) : orbitRadius;

        for (int i = 0; i < 8; i++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            Vector3 candidate = new Vector3(
                home.x + Mathf.Cos(ang) * radius,
                transform.position.y,
                home.z + Mathf.Sin(ang) * radius);

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, radius + _currentOffset + 2f, NavMesh.AllAreas))
                continue;
            if (DungeonStartRoomSanctuary.BlocksUnawareDestination(hit.position, awareOfPlayer: false))
                continue;

            agent.isStopped = false;
            agent.SetDestination(ClampDestination(hit.position));
            return;
        }
    }

    // ------------------------------------------------------------------
    // 高さ ― 天井が決める
    // ------------------------------------------------------------------

void UpdateHeight()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        float floorY = transform.position.y - agent.baseOffset;

        if (Time.time >= _nextCeilingProbe)
        {
            _nextCeilingProbe = Time.time + ceilingProbeInterval;
            _rawHeadroomPlan = MeasureHeadroom(floorY, out _rawHeadroomHere);
        }

        // つらら・岩の多い天井は、動くたびに測った値が細かく上下する。
        // 低くなるほうはすぐ受け入れ、高くなるほうはしばらく待ってからゆっくり戻す。
        FilterHeadroom(ref _ceilingHeadroom, _rawHeadroomPlan, ref _planHoldUntil, ceilingReleaseDelay, ceilingReleaseSpeed, dt);
        FilterHeadroom(ref _headroomHere, _rawHeadroomHere, ref _hereHoldUntil, ceilingReleaseDelay * 0.5f, ceilingReleaseSpeed * 2f, dt);

        // 気づいた直後（叫ぶ前）はまだ床すれすれ。
        bool skimming = _mode == WatcherMode.Skim || (_mode == WatcherMode.Rise && !_popped);
        float bodyHeight = Mathf.Max(0.1f, bodyTopLocal - bodyBottomLocal);
        // 天井が低いときは、まず床との隙間を詰めて（低く飛んで）収める。縮むのは、床すれすれでも入らないときだけ。
        // （浮いたままの隙間で縮みを計算すると、戸口や通路のたびに 8 割まで縮んで、大きさがころころ変わって見える。）
        float baseClearance = skimming ? skimFloorClearance : hoverFloorClearance;
        float fitClearance = _ceilingHeadroom - ceilingClearance - bodyHeight;
        float floorClearance = Mathf.Min(baseClearance, Mathf.Max(skimFloorClearance, fitClearance));
        float needed = bodyHeight + ceilingClearance + floorClearance;

        // 収まらないぶんだけ体を縮める（触手を畳む）。
        float targetScale = Mathf.Clamp(_ceilingHeadroom / Mathf.Max(0.01f, needed), minSqueezeScale, 1f);
        _squeezeScale = Mathf.SmoothDamp(_squeezeScale, targetScale, ref _squeezeVelocity, squeezeSmoothTime);
        ApplySqueezeScale();

        float top = bodyTopLocal * _squeezeScale;
        float bottom = bodyBottomLocal * _squeezeScale;
        float maxOffset = _ceilingHeadroom - ceilingClearance - top;
        float minOffset = floorClearance - bottom;
        float desired = skimming ? skimBaseOffset : hoverBaseOffset;

        if (maxOffset < minOffset)
            _targetOffset = (maxOffset + minOffset) * 0.5f;
        else
            _targetOffset = Mathf.Clamp(desired, minOffset, maxOffset);

        _targetOffset = Mathf.Max(0f, _targetOffset);

        // ばねで追う。一定速度で寄せると機械の昇降に見える ――
        // 加速して少し行き過ぎ、ふわっと戻るのが生き物の浮き方。
        float k = heightSpringStiffness;
        float c = 2f * heightSpringDamping * Mathf.Sqrt(k);
        _offsetVel += (k * (_targetOffset - _currentOffset) - c * _offsetVel) * dt;
        _offsetVel = Mathf.Clamp(_offsetVel, -descendSpeed * 1.6f, Mathf.Max(ascendSpeed * 2.5f, riseKickSpeed));
        _currentOffset += _offsetVel * dt;

        float floorMin = Mathf.Max(0f, floorClearance * 0.5f - bottom);
        if (_currentOffset < floorMin)
        {
            _currentOffset = floorMin;
            if (_offsetVel < 0f) _offsetVel = 0f;
        }

        // 保険。真上の天井には食い込ませない。ただし一瞬で詰めると瞬間移動に見えるので速さに上限をつける。
        // （先読みの値は使わない。先の天井で今の高さを切ると、つららが視界に入った瞬間に落ちる。）
        float hardCap = Mathf.Max(0f, _headroomHere - top - 0.05f);
        if (_currentOffset > hardCap)
        {
            _currentOffset = Mathf.MoveTowards(_currentOffset, hardCap, ceilingCapCorrectSpeed * dt);
            if (_offsetVel > 0f) _offsetVel = 0f;
        }

        agent.baseOffset = _currentOffset;
    }

    void ApplySqueezeScale()
    {
        Vector3 s = transform.localScale;
        if (Mathf.Abs(s.x - _squeezeScale) > 0.001f)
            transform.localScale = new Vector3(_squeezeScale, _squeezeScale, _squeezeScale);
    }

    /// <summary>
    /// 今いる場所と、進行方向の先の天井を測って、一番低いものを返す（床からの高さ）。
    /// 先を測らないと、通路に頭から突っ込んでから下がることになる。
    /// </summary>
float MeasureHeadroom(float floorY, out float here)
    {
        here = CeilingHeadroomAt(transform.position, floorY);
        float head = here;

        Vector3 vel = agent.velocity;
        vel.y = 0f;
        float speed = vel.magnitude;
        if (speed < 0.2f || ceilingLookAheadSeconds <= 0f)
            return head;

        Vector3 dir = vel / speed;
        float lookAhead = Mathf.Min(speed * ceilingLookAheadSeconds, ceilingLookAheadMaxMeters);

        for (int step = 1; step <= 2; step++)
        {
            Vector3 p = transform.position + dir * (lookAhead * step / 2f);
            float aheadFloor = floorY;
            if (NavMesh.SamplePosition(new Vector3(p.x, floorY, p.z), out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                aheadFloor = hit.position.y;

            float h = CeilingHeadroomAt(p, aheadFloor);
            if (h < head)
                head = h;
        }

        return head;
    }

static void FilterHeadroom(ref float value, float raw, ref float holdUntil, float delay, float riseSpeed, float dt)
    {
        if (raw <= value)
        {
            value = raw;
            holdUntil = Time.time + delay;
        }
        else if (Time.time >= holdUntil)
        {
            value = Mathf.MoveTowards(value, raw, riseSpeed * dt);
        }
    }


    float CeilingHeadroomAt(Vector3 worldPos, float floorY)
    {
        float r = bodyProbeRadius * _squeezeScale;
        float bestY = floorY + ceilingProbeDistance;

        for (int i = 0; i < 5; i++)
        {
            Vector3 o = new Vector3(worldPos.x, floorY + 0.35f, worldPos.z);
            if (i == 1) o.x += r;
            else if (i == 2) o.x -= r;
            else if (i == 3) o.z += r;
            else if (i == 4) o.z -= r;

            int n = Physics.RaycastNonAlloc(o, Vector3.up, s_upHits, ceilingProbeDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                Collider c = s_upHits[k].collider;
                if (c == null || c.transform.IsChildOf(transform) || c.attachedRigidbody != null)
                    continue;
                if (!CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                    continue;
                float y = s_upHits[k].point.y;
                if (y < bestY)
                    bestY = y;
            }
        }

        return Mathf.Max(1.2f, bestY - floorY);
    }

    // ------------------------------------------------------------------
    // 壁への押し戻し
    // ------------------------------------------------------------------

    /// <summary>
    /// NavMeshAgent.radius はナビ用の値で、見た目の体（SolidBody）より小さい。
    /// そのままだと通路の角で体が壁を抜けるので、実寸で重なりを測って水平に押し出す。
    /// </summary>
    void ResolveWallPenetration()
    {
        if (solidBody == null || !solidBody.enabled || !agent.isOnNavMesh)
            return;

        Transform st = solidBody.transform;
        Vector3 ls = st.lossyScale;
        float sr = Mathf.Max(Mathf.Abs(ls.x), Mathf.Abs(ls.z));
        float sh = Mathf.Abs(ls.y);
        float r = solidBody.radius * sr;
        float h = Mathf.Max(solidBody.height * sh, r * 2f);

        Vector3 c = st.TransformPoint(solidBody.center);
        Vector3 up = st.up;
        Vector3 p0 = c + up * (h * 0.5f - r);
        Vector3 p1 = c - up * (h * 0.5f - r);

        int n = Physics.OverlapCapsuleNonAlloc(p0, p1, r, s_overlapBuf,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (n <= 0)
            return;

        Vector3 push = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            Collider col = s_overlapBuf[i];
            if (col == null || col.transform.IsChildOf(transform) || col.attachedRigidbody != null)
                continue;
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(col))
                continue;
            if (!Physics.ComputePenetration(solidBody, st.position, st.rotation,
                    col, col.transform.position, col.transform.rotation,
                    out Vector3 dir, out float dist))
                continue;

            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f)
                continue;
            push += dir.normalized * dist;
        }

        if (push.sqrMagnitude < 1e-6f)
            return;

        agent.Move(Vector3.ClampMagnitude(push, wallPushSpeed * Time.deltaTime));
    }

    // ------------------------------------------------------------------
    // 見た目 ― 上下のゆらぎ・バンク・注視
    // ------------------------------------------------------------------

    void LateUpdate()
    {
        // 時間が止まっている間（Time.timeScale = 0：一時停止・メニューなど）は姿勢を動かさない。
        // 以前は 0.0001 で割っていたので、止まった瞬間の速度の差が数万倍の加速度になり、
        // SmoothDamp（deltaTime 0）と重なって NaN → Tilt の回転が壊れてエラーが出続けた（2026-10-08）。
        if (Time.deltaTime <= 0f)
            return;
        float dt = Time.deltaTime;

        Vector3 vel = agent != null && agent.isActiveAndEnabled ? agent.velocity : Vector3.zero;
        vel.y = 0f;
        Vector3 rawAccel = (vel - _prevVelocity) / dt;
        _prevVelocity = vel;
        _smoothedAcceleration = Vector3.SmoothDamp(_smoothedAcceleration, rawAccel, ref _accelerationVelocity, accelerationSmoothTime);

        TickBob(vel.magnitude);
        TickTilt(vel);
        TickMuzzle();
    }

    void TickBob(float planarSpeed)
    {
        if (!_hasBobBase || bobAmplitude <= 0f)
            return;

        float damp = 1f - Mathf.Clamp01(planarSpeed / Mathf.Max(0.1f, chaseSpeed)) * bobSpeedDamping;
        _bobPhase += Time.deltaTime * (Mathf.PI * 2f / Mathf.Max(0.01f, bobPeriodSeconds));
        Vector3 p = _bobBaseLocalPos;
        // 正弦ひとつだと機械的なので、周期の違う揺れを重ねて、漕ぎの持ち上がりを足す。
        float wobble = Mathf.Sin(_bobPhase) * 0.75f + Mathf.Sin(_bobPhase * 2.37f + 1.3f) * 0.25f;
        p.y += wobble * bobAmplitude * damp + StrokePush * strokeBobLift;
        bobTarget.localPosition = p;
    }

    void TickTilt(Vector3 planarVelocity)
    {
        if (tiltTarget == null)
            return;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        Vector3 localAccel = transform.InverseTransformDirection(_smoothedAcceleration);
        Vector3 localVel = transform.InverseTransformDirection(planarVelocity);

        float targetRoll = -(localAccel.x * bankPerLateralAcceleration + localVel.x * bankPerLateralSpeed);
        float targetPitch = localAccel.z * pitchPerForwardAcceleration;

        // 突進の溜め: 行く方向と逆へのけぞる（予備動作）。これがあると突進が読める。
        if (_dartState == DartState.Windup)
        {
            Vector3 d = transform.InverseTransformDirection(_dartDir);
            targetRoll += d.x * windupLeanDegrees;
            targetPitch += -d.z * windupLeanDegrees;
        }

        targetRoll = Mathf.Clamp(targetRoll, -maxBankDegrees, maxBankDegrees);
        targetPitch = Mathf.Clamp(targetPitch, -maxAccelerationPitchDegrees, maxAccelerationPitchDegrees);
        targetPitch += ResolveGazePitch();

        _roll = Mathf.SmoothDampAngle(_roll, targetRoll, ref _rollVelocity, tiltSmoothTime);
        _pitch = Mathf.SmoothDampAngle(_pitch, targetPitch, ref _pitchVelocity, tiltSmoothTime);

        // 反動・怯みの揺れ戻し（ばね）。
        float kk = kickStiffness;
        float kc = 2f * kickDamping * Mathf.Sqrt(kk);
        _kickPitchVel += (-kk * _kickPitch - kc * _kickPitchVel) * dt;
        _kickPitch += _kickPitchVel * dt;
        _kickRollVel += (-kk * _kickRoll - kc * _kickRollVel) * dt;
        _kickRoll += _kickRollVel * dt;

        // 万一 NaN が入っても、次のフレームで元に戻す（一度入ると毎フレーム壊れ続けるため）。
        if (float.IsNaN(_roll) || float.IsNaN(_pitch) || float.IsNaN(_kickPitch) || float.IsNaN(_kickRoll))
        {
            _roll = _pitch = _rollVelocity = _pitchVelocity = 0f;
            _kickPitch = _kickRoll = _kickPitchVel = _kickRollVel = 0f;
            _smoothedAcceleration = _accelerationVelocity = Vector3.zero;
        }

        tiltTarget.localRotation = Quaternion.Euler(_pitch + _kickPitch, 0f, _roll + _kickRoll);
    }

    /// <summary>プレイヤーの方へ体を倒して「見ている」を出す。高い所にいるほど深くお辞儀する。</summary>
    float ResolveGazePitch()
    {
        if (gazeWeight <= 0.001f || _player == null || _mode == WatcherMode.Skim)
            return 0f;

        Vector3 eye = eyeBone != null ? eyeBone.position : transform.position + Vector3.up * (bodyTopLocal * 0.5f * _squeezeScale);
        Vector3 to = _player.position + Vector3.up * gazeTargetHeight - eye;
        float horizontal = new Vector2(to.x, to.z).magnitude;
        if (horizontal < 0.05f)
            horizontal = 0.05f;

        float pitch = Mathf.Atan2(-to.y, horizontal) * Mathf.Rad2Deg;
        pitch = Mathf.Clamp(pitch, -gazeMaxUpDegrees, gazeMaxDownDegrees);
        return pitch * gazeWeight;
    }

    /// <summary>溜めと発射の位置を目の真ん前に合わせる。アニメーションと傾きの後に置く。</summary>
    void TickMuzzle()
    {
        if (castOrigin == null || eyeBone == null)
            return;

        Vector3 gaze = bodyBone != null ? eyeBone.position - bodyBone.position : transform.forward;
        if (gaze.sqrMagnitude < 1e-4f)
            gaze = transform.forward;
        gaze.Normalize();

        castOrigin.SetPositionAndRotation(
            eyeBone.position + gaze * (muzzleForwardFromEye * _squeezeScale),
            Quaternion.LookRotation(gaze, Vector3.up));
    }

    // ------------------------------------------------------------------
    // 持ち場
    // ------------------------------------------------------------------

    Vector3 ResolveHome()
    {
        if (anchor != null && !_hasPerch)
            return new Vector3(anchor.position.x, 0f, anchor.position.z);
        return _homeXZ;
    }

    float ResolveLeash() => _hasPerch ? perchLeashRadius : leashRadius;

    /// <summary>自分の部屋の内側へ XZ を押し込む。未発見のときだけ使う（追跡中は部屋を出る）。</summary>
    Vector3 ClampToRoom(Vector3 p, float extraMargin = 0f)
    {
        if (!_hasRoomBounds)
            return p;
        float m = roomWallMargin + extraMargin;
        float minX = _roomBounds.min.x + m, maxX = _roomBounds.max.x - m;
        float minZ = _roomBounds.min.z + m, maxZ = _roomBounds.max.z - m;
        if (minX > maxX) minX = maxX = _roomBounds.center.x;
        if (minZ > maxZ) minZ = maxZ = _roomBounds.center.z;
        p.x = Mathf.Clamp(p.x, minX, maxX);
        p.z = Mathf.Clamp(p.z, minZ, maxZ);
        return p;
    }

    Bounds MeasureRoomInterior(Bounds outer)
    {
        Vector3 center = outer.center;
        float y = center.y - outer.extents.y + 1.5f;
        Vector3 origin = new Vector3(center.x, y, center.z);
        float px = MeasureWall(origin, Vector3.right, outer.extents.x);
        float nx = MeasureWall(origin, Vector3.left, outer.extents.x);
        float pz = MeasureWall(origin, Vector3.forward, outer.extents.z);
        float nz = MeasureWall(origin, Vector3.back, outer.extents.z);
        var b = new Bounds();
        b.SetMinMax(new Vector3(center.x - nx, outer.min.y, center.z - nz), new Vector3(center.x + px, outer.max.y, center.z + pz));
        return b;
    }

    float MeasureWall(Vector3 origin, Vector3 dir, float maxDistance)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, dir, maxDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = maxDistance;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c.transform.IsChildOf(transform) || c.attachedRigidbody != null)
                continue;
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                continue;
            if (hits[i].distance < best)
                best = hits[i].distance;
        }
        return best;
    }

    Vector3 ClampDestination(Vector3 p)
    {
        if (!_hasRoomBounds || _mode != WatcherMode.Skim)
            return p;
        Vector3 c = ClampToRoom(p);
        if ((c - p).sqrMagnitude < 1e-4f)
            return p;
        return NavMesh.SamplePosition(c, out NavMeshHit h, 1.5f, NavMesh.AllAreas) ? h.position : transform.position;
    }

    /// <summary>
    /// 自分が湧いた部屋の <see cref="DungeonWatcherPerch"/> から、出口側の1つを選んでそこを持ち場にする。
    /// </summary>
    void TryResolvePerch()
    {
        _perchTried = true;

        DungeonWatcherPerch[] perches =
            FindObjectsByType<DungeonWatcherPerch>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        if (perches == null || perches.Length == 0)
            return;

        DungeonModule[] modules =
            FindObjectsByType<DungeonModule>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        DungeonModule myRoom = null;
        DungeonModule start = null;
        for (int i = 0; i < modules.Length; i++)
        {
            DungeonModule m = modules[i];
            if (m == null)
                continue;
            if (m.kind == ModuleKind.Start && start == null)
                start = m;
            if (myRoom == null && m.kind == ModuleKind.Room && m.ContainsWorldPositionXZ(transform.position))
                myRoom = m;
        }

        if (myRoom == null)
            return;

        _roomBounds = MeasureRoomInterior(myRoom.WorldBounds());
        _hasRoomBounds = true;

        DungeonModule stair = null;
        float stairSqr = float.MaxValue;
        Vector3 roomCenter = myRoom.WorldBounds().center;
        for (int i = 0; i < modules.Length; i++)
        {
            DungeonModule m = modules[i];
            if (m == null || m.kind != ModuleKind.Stair)
                continue;
            float d = (m.WorldBounds().center - roomCenter).sqrMagnitude;
            if (d < stairSqr)
            {
                stairSqr = d;
                stair = m;
            }
        }

        DungeonWatcherPerch best = null;
        float bestScore = float.MaxValue;
        for (int i = 0; i < perches.Length; i++)
        {
            DungeonWatcherPerch perch = perches[i];
            if (perch == null || perch.GetComponentInParent<DungeonModule>() != myRoom)
                continue;
            if (IsPerchTakenByOther(perch, this))
                continue;

            float score;
            if (stair != null)
                score = (perch.SocketPosition - stair.WorldBounds().center).sqrMagnitude;
            else if (start != null)
                score = -(perch.SocketPosition - start.WorldBounds().center).sqrMagnitude;
            else
                score = 0f;

            if (score < bestScore)
            {
                bestScore = score;
                best = perch;
            }
        }

        if (best == null)
            return;

        if (!NavMesh.SamplePosition(best.transform.position, out NavMeshHit hit, 3f, NavMesh.AllAreas))
            return;

        Vector3 perchPos = hit.position;
        Vector3 inset = ClampToRoom(perchPos, perchStrafeRadius);
        if ((inset - perchPos).sqrMagnitude > 1e-4f && NavMesh.SamplePosition(inset, out NavMeshHit insetHit, 2f, NavMesh.AllAreas))
            perchPos = insetHit.position;

        agent.Warp(perchPos);
        _homeXZ = new Vector3(perchPos.x, 0f, perchPos.z);
        _hasPerch = true;

        ReleasePerchClaim();
        _claimedPerch = best;
        s_perchClaims[best] = this;
    }

    // ------------------------------------------------------------------
    // 攻撃
    // ------------------------------------------------------------------

    bool TryStartAttack(float planarDistance)
    {
        if (!enableAttacks || attacks == null || attacks.Length == 0 || _player == null)
            return false;
        if (Time.time < _nextAttackTime)
            return false;

        WizardAttackBase best = null;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < attacks.Length; i++)
        {
            WizardAttackBase attack = attacks[i];
            if (attack == null || !attack.isActiveAndEnabled)
                continue;

            float score = attack.GetSelectionScore(_attackContext, planarDistance);
            if (float.IsNegativeInfinity(score) || score <= bestScore)
                continue;

            best = attack;
            bestScore = score;
        }

        if (best == null)
            return false;

        float maxFacing = best.GetMaxFacingDeltaDegrees(attackMaxFacingDeltaDegrees);
        if (_attackContext.GetPlanarFacingDeltaDegrees(_player.position) > maxFacing)
            return false;

        if (!best.TryPayCost(_attackContext))
            return false;

        _activeAttack = best;
        _attackRoutine = StartCoroutine(RunAttackRoutine(best, _player));
        return true;
    }

    IEnumerator RunAttackRoutine(WizardAttackBase attack, Transform player)
    {
        _attackContext.Animator = animator;
        _attackContext.StopForAttack();
        DriveAnimator(0f, false, true);

        EnemySkillRewardOnDeath skillReward = EnemySkillRewardOnDeath.FindOn(transform);
        skillReward?.BeginAttack(attack.AttackId);
        AttackStarted?.Invoke();


        try
        {
            yield return attack.Execute(_attackContext, player);

            if (attack.RecoverySeconds > 0f)
                yield return new WaitForSeconds(attack.RecoverySeconds);
        }
        finally
        {
            skillReward?.EndAttack(attack.AttackId);
            ApplyAttackTempo(attack, globalAttackGapSeconds);
            FinishAttackRoutine();
        }
    }

    void ApplyAttackTempo(WizardAttackBase attack, float gapSeconds)
    {
        float gap = Mathf.Max(0f, gapSeconds);
        if (attack != null)
        {
            attack.MarkUsed();
            attack.ApplyGlobalGap(gap);
        }

        _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + gap);
    }

    void FinishAttackRoutine()
    {
        _activeAttack = null;
        _attackRoutine = null;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
            agent.isStopped = false;
    }

    void StopAttackRoutine(float gapSeconds, WizardAttackBase fallbackAttack)
    {
        WizardAttackBase attack = _activeAttack != null ? _activeAttack : fallbackAttack;

        if (_attackRoutine != null)
        {
            if (_activeAttack != null)
                EnemySkillRewardOnDeath.FindOn(transform)?.EndAttack(_activeAttack.AttackId);

            StopCoroutine(_attackRoutine);
            _attackRoutine = null;
        }

        _activeAttack?.Cancel(_attackContext);
        _activeAttack = null;

        ApplyAttackTempo(attack, gapSeconds);
        FinishAttackRoutine();
    }

    WizardAttackBase FindAttackById(string attackId)
    {
        if (string.IsNullOrEmpty(attackId) || attacks == null)
            return null;

        for (int i = 0; i < attacks.Length; i++)
        {
            if (attacks[i] != null && attacks[i].AttackId == attackId)
                return attacks[i];
        }

        return null;
    }

    /// <summary>吸収（＝奪取）された。畳み方は呪文コンポーネント側の設定に従う。</summary>
    public void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info)
    {
        WizardAttackBase attack = _activeAttack ?? FindAttackById(info.AttackId);
        if (attack == null)
            return;

        // 照射ビームを口で受けられても、照射は止めない（2026-10-28 本人「魔方陣以外のとこを吸って止まるのはおかしい」）。
        // 止まるのは魔法陣（詠唱中）を吸われたときだけ。
        if (PlayerAbsorbState.LastAbsorbKind == AbsorbKind.Beam
            && attack is WizardFireBoltAttack bolt && bolt.IsSustainingBeam)
            return;

        switch (attack.AbsorbCancelMode)
        {
            case EnemyAbsorbCancelMode.CancelDodgedInstanceOnly:
                if (attack.CancelDodgedInstance(_attackContext, in info))
                    EnemyAbsorbCancelUtility.ShowConfusedMark(transform);
                _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + absorbedGapSeconds);
                break;

            case EnemyAbsorbCancelMode.CancelWholeAttack:
                EnemyAbsorbCancelUtility.CancelDodgedInstance(in info);
                StopAttackRoutine(absorbedGapSeconds, attack);
                EnemyAbsorbCancelUtility.ShowConfusedMark(transform);
                break;

            case EnemyAbsorbCancelMode.None:
            default:
                break;
        }
    }

    // ------------------------------------------------------------------
    // 死亡 → 墜落
    // ------------------------------------------------------------------

    void HandleDeath()
    {
        if (_falling || _fallen)
            return;

        CancelDart(false);

        if (_attackRoutine != null || _activeAttack != null)
            StopAttackRoutine(0f, null);

        if (isActiveAndEnabled)
            StartCoroutine(FallRoutine());
        else
            _fallen = true;
    }

    IEnumerator FallRoutine()
    {
        _falling = true;

        Vector3 start = transform.position;
        float groundY = ResolveGroundY(start);

        if (agent != null && agent.enabled)
            agent.enabled = false;

        float drop = start.y - groundY;
        if (drop > 0.05f)
        {
            float t = 0f;
            float duration = Mathf.Max(0.05f, deathFallSeconds);
            while (t < duration && this != null)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / duration);
                Vector3 p = transform.position;
                p.y = Mathf.Lerp(start.y, groundY, u * u);
                transform.position = p;
                yield return null;
            }

            if (deathFallImpactClip != null)
                CombatOneShotAudio.PlayAtPoint(deathFallImpactClip, transform.position, deathFallImpactVolume, 0.95f, 1.05f);
            if (deathFallCameraShake > 0f)
                GameplayCameraShake.Impulse(deathFallCameraShake, 0.22f);
        }

        _falling = false;
        _fallen = true;
    }

    float ResolveGroundY(Vector3 from)
    {
        float fallback = from.y - (agent != null ? agent.baseOffset : _currentOffset);
        RaycastHit[] hits = Physics.RaycastAll(from + Vector3.up * 0.2f, Vector3.down, 40f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float best = float.MaxValue;
        float y = fallback;
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit h = hits[i];
            if (h.collider == null || h.collider.transform.IsChildOf(transform))
                continue;
            if (h.distance < best)
            {
                best = h.distance;
                y = h.point.y;
            }
        }

        return y;
    }

    // ------------------------------------------------------------------

    void FaceTarget(Vector3 worldPos, float degreesPerSecond = -1f)
    {
        Vector3 to = worldPos - transform.position;
        to.y = 0f;
        FaceDirection(to, degreesPerSecond);
    }

    void FaceDirection(Vector3 planarDir, float degreesPerSecond = -1f)
    {
        planarDir.y = 0f;
        if (planarDir.sqrMagnitude < 1e-6f)
            return;
        float speed = degreesPerSecond > 0f ? degreesPerSecond : turnSpeedDegrees;
        Quaternion target = Quaternion.LookRotation(planarDir.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, speed * Time.deltaTime);
    }

    void StopAgent()
    {
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            return;
        if (!agent.isStopped)
        {
            agent.ResetPath();
            agent.isStopped = true;
        }
    }

    void CacheAnimatorParameters()
    {
        _hasSpeed = _hasMove = _hasAlert = _hasSense = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorSpeedParam)
            { _animSpeedId = p.nameHash; _hasSpeed = true; }
            else if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorMoveBoolParam)
            { _animMoveId = p.nameHash; _hasMove = true; }
            else if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorAlertBoolParam)
            { _animAlertId = p.nameHash; _hasAlert = true; }
            else if (p.type == AnimatorControllerParameterType.Trigger && p.name == animatorSenseTriggerName)
            { _animSenseId = p.nameHash; _hasSense = true; }
        }
    }

    void DriveAnimator(float planarSpeed, bool moving, bool alert)
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        float target = planarSpeed * animatorSpeedScale;
        if (animatorSpeedSmoothing > 0f)
            _animSpeedSmoothed = Mathf.Lerp(_animSpeedSmoothed, target, 1f - Mathf.Exp(-animatorSpeedSmoothing * Time.deltaTime));
        else
            _animSpeedSmoothed = target;

        if (_hasSpeed) animator.SetFloat(_animSpeedId, _animSpeedSmoothed);
        if (_hasMove) animator.SetBool(_animMoveId, moving);
        if (_hasAlert) animator.SetBool(_animAlertId, alert);
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        Vector3 home = Application.isPlaying
            ? new Vector3(_homeXZ.x, transform.position.y, _homeXZ.z)
            : (anchor != null ? anchor.position : transform.position);
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.4f);
        Gizmos.DrawWireSphere(home, _hasPerch ? perchStrafeRadius : orbitRadius);
        Gizmos.color = new Color(1f, 0.9f, 0.2f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, personalSpaceRadius);
        Gizmos.color = new Color(1f, 0.4f, 0.3f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, standoffMaxDistance);

        if (!Application.isPlaying)
            return;

        float top = transform.position.y + bodyTopLocal * _squeezeScale;
        float bottom = BodyBottomWorldY;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(new Vector3(transform.position.x, bottom, transform.position.z),
                        new Vector3(transform.position.x, top, transform.position.z));
        Gizmos.color = Color.green;
        float floorY = transform.position.y - _currentOffset;
        Gizmos.DrawLine(new Vector3(transform.position.x - 1f, floorY + _ceilingHeadroom, transform.position.z),
                        new Vector3(transform.position.x + 1f, floorY + _ceilingHeadroom, transform.position.z));
    }
#endif
}
