using UnityEngine;

/// <summary>
/// プレイヤーの行動を <see cref="DungeonVibration"/> に流す。プレイヤーに1つ付ける。
///
/// **既存ファイルを1行も触らずに済ませてある。**
/// 理由: プレイヤーとコンボの実装は全部屋・全戦闘の共通資産で、
/// つらら部屋1つの都合で編集を入れると、後で別の部屋の都合でまた編集が入って腐る。
/// 幸い必要な情報は全部 public で出ている。
///
/// ・ダッシュ判定  → <c>SimplePlayerController.IsDashingForAttack</c>
/// ・接地判定      → <c>IsGroundedNow</c> / <c>CurrentVerticalVelocity</c>
/// ・攻撃の命中    → <c>SimpleSwordAttack.GlobalSwordHit</c>（静的イベント。命中が確定した時だけ飛ぶ）
///
/// 足音そのもの（<c>EmitFootstepCombatSound</c>）に相乗りしなかったのは、
/// あちらが足音クリップの設定有無で早期 return するため。
/// **衝撃が鳴るかどうかがオーディオの設定に左右されるのは事故のもと。**
/// 代わりに同じ間隔（走りの足音 0.32 秒）で自前に刻む。
/// </summary>
[DisallowMultipleComponent]
public class PlayerVibrationEmitter : MonoBehaviour
{
    [Header("ダッシュの足音")]
    [Tooltip("走っている間、この間隔で衝撃を出す。SimplePlayerController の " +
             "footstepIntervalRunSeconds (0.32) に合わせてある。ズレると足音と衝撃が別々に感じられる。")]
    [SerializeField, Min(0.05f)] float dashStepInterval = 0.32f;

    [Tooltip("走り出した最初の1歩をすぐ出すか。**ON 推奨。**" +
             "走った瞬間に答えが出るのがこの部屋の主眼なので、ここで待たせると学習が鈍る。")]
    [SerializeField] bool emitOnDashStart = true;

    [Tooltip("この速さ未満なら足音扱いしない（その場で足踏みしても落ちないように）。")]
    [SerializeField, Min(0f)] float minHorizontalSpeed = 0.6f;

    [Header("落下位置の先読み")]

    [Tooltip("進行方向の先に衝撃を出す。**これが無いと後ろのつららしか落ちない。**\n" +
             "つららはヒビ(0.22秒)＋落下(約0.4秒)で着弾までおよそ 0.62 秒かかる。\n" +
             "ダッシュ速度 6.8m/s だとその間に 4.2m 進むので、\n" +
             "足元を中心に揺らすと、落ちる頃には必ず通り過ぎた後になり、走っても当たらない。\n" +
             "着弾する頃に自分がいる位置を中心にすることで、初めて『走ると危ない』が成立する。\n" +
             "副次効果として、床の予兆の輪が**前方に出る**ので見えるようになり、\n" +
             "止まる／曲がるという判断が実際にできるようになる。")]
    [SerializeField] bool leadAhead = true;

    [Tooltip("何秒先を狙うか。つらら側の crackSeconds ＋ 落下時間 に合わせる。")]
    [SerializeField, Range(0f, 1.5f)] float leadSeconds = 0.62f;

    [Tooltip("先読みの上限距離。長すぎると足元が安全地帯になって、立ち止まる意味が消える。")]
    [SerializeField, Min(0f)] float maxLeadDistance = 5f;

    [Header("着地")]
    [Tooltip("この落下速度を超えて着地したら衝撃を出す。")]
    [SerializeField, Min(0f)] float minLandingFallSpeed = 3.5f;

    [Header("攻撃")]
    [Tooltip("通常攻撃の命中で衝撃を出す。**敵の真上のつららを狙って落とすための主要手段。**")]
    [SerializeField] bool emitOnWeaponHit = true;

    [Header("デバッグ")]
    [Tooltip("衝撃を出すたびにログを出す。調整中だけ ON。")]
    [SerializeField] bool logEmits = false;

    SimplePlayerController controller;
    CharacterController cc;

    float stepTimer;
    bool wasDashing;
    bool wasGrounded = true;
    float peakFallSpeed;

    void Awake()
    {
        controller = this.GetComponentOrNull<SimplePlayerController>()
                  ?? GetComponentInParent<SimplePlayerController>();
        cc = this.GetComponentOrNull<CharacterController>() ?? GetComponentInParent<CharacterController>();
    }

    void OnEnable()
    {
        if (emitOnWeaponHit) SimpleSwordAttack.GlobalSwordHit += OnSwordHit;
    }

    void OnDisable()
    {
        SimpleSwordAttack.GlobalSwordHit -= OnSwordHit;
    }

    void Update()
    {
        if (controller == null) return;

        TickDashSteps();
        TickLanding();
    }

    void TickDashSteps()
    {
        bool grounded = controller.IsGroundedNow;
        bool dashing = grounded && controller.IsDashingForAttack && MovingFastEnough();

        if (!dashing)
        {
            wasDashing = false;
            stepTimer = 0f;
            return;
        }

        if (!wasDashing)
        {
            wasDashing = true;
            stepTimer = emitOnDashStart ? dashStepInterval : 0f;
        }

        stepTimer += Time.deltaTime;
        if (stepTimer < dashStepInterval) return;
        stepTimer = 0f;

        // ---- 足元。これは必ず出す ----
        Vector3 foot = transform.position;
        DungeonVibration.EmitFootstep(foot, true, transform);

        // ---- 進行方向の先。**足元とは別に、もう1発出す** ----
        //
        // 最初は「中心ごと前へずらす」実装にしたら、逆に落ちなくなった。
        // 前方は岩棚を避けて残した**安全な帯**で、そこにつららが無い。
        // 一方で横のかたまりまでの距離は伸びるので、効きが落ちる:
        //   3m 横のつらら … ずらす前 1-3.0/6=0.50 → ずらした後 1-5.2/6=0.13（4分の1）
        //
        // 中心を動かすのではなく、足元はそのままで前方に足す。
        // 前方は2発ぶん重なるので先に閾値へ届き、「走り込んだ先が崩れる」が成立する。
        // 横のつららもこれまで通り反応する。
        Vector3 ahead;
        if (TryResolveLeadPoint(out ahead))
        {
            // カメラは足元の1発ぶんだけ揺らす。2発ぶん揺らすと画面が落ち着かない。
            DungeonVibration.Emit(ahead, DungeonVibration.DashStepStrength,
                                  DungeonVibration.DashStepRadius,
                                  DungeonVibration.Kind.DashStep, transform, 0f);
        }

        if (logEmits)
            Debug.Log($"[Vibration] dash step 足元 {foot}" +
                      (TryResolveLeadPoint(out ahead) ? $" ＋ 前方 {ahead}" : " (前方なし)"), this);
    }

    /// <summary>
    /// **着弾する頃に自分がいる場所。** 走っている間だけ有効。
    /// つららはヒビ＋落下で約 <see cref="leadSeconds"/> 秒かかるので、
    /// 今いる場所を揺らしても、落ちる頃には通り過ぎている。
    /// </summary>
    bool TryResolveLeadPoint(out Vector3 point)
    {
        point = transform.position;
        if (!leadAhead || cc == null || leadSeconds <= 0f) return false;

        Vector3 v = cc.velocity; v.y = 0f;
        if (v.sqrMagnitude < 0.04f) return false;   // 止まっているなら足元だけでよい

        float lead = Mathf.Min(v.magnitude * leadSeconds, maxLeadDistance);
        if (lead < 0.5f) return false;
        point = transform.position + v.normalized * lead;
        return true;
    }

    bool MovingFastEnough()
    {
        if (minHorizontalSpeed <= 0f) return true;
        if (cc == null) return true;
        Vector3 v = cc.velocity; v.y = 0f;
        return v.sqrMagnitude >= minHorizontalSpeed * minHorizontalSpeed;
    }

    void TickLanding()
    {
        bool grounded = controller.IsGroundedNow;

        if (!grounded)
        {
            // 空中にいる間の最大落下速度を覚えておく。高く落ちるほど強い衝撃にする。
            float vy = controller.CurrentVerticalVelocity;
            if (vy < 0f) peakFallSpeed = Mathf.Max(peakFallSpeed, -vy);
            wasGrounded = false;
            return;
        }

        if (!wasGrounded)
        {
            if (peakFallSpeed >= minLandingFallSpeed)
            {
                DungeonVibration.EmitLanding(transform.position, peakFallSpeed, transform);
                if (logEmits) Debug.Log($"[Vibration] landing fallSpeed={peakFallSpeed:F1}", this);
            }
            peakFallSpeed = 0f;
        }
        wasGrounded = true;
    }

    void OnSwordHit(Collider hit)
    {
        // 命中が確定した時だけ飛んでくる（空振りでは飛ばない）ので、そのまま流してよい。
        // 位置は当たったコライダー側を使う。敵の真上のつららを狙う設計なので、
        // プレイヤーの足元ではなく**敵の位置**から衝撃が出るのが正しい。
        Vector3 p = hit != null ? hit.ClosestPoint(transform.position + Vector3.up) : transform.position;
        DungeonVibration.EmitWeaponHit(p, transform);
        if (logEmits) Debug.Log($"[Vibration] weapon hit @ {p}", this);
    }
}
