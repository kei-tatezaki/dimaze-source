using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵の飛翔弾（弓矢など）。<see cref="PlayerDamageReceiveGate"/> 経由でプレイヤーへダメージ。
/// 壁・プレイヤーともにコライダー（Trigger）で判定する。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public class EnemyRangedProjectile : MonoBehaviour
{
    static readonly List<EnemyRangedProjectile> s_activeThreats = new();

    [SerializeField, Min(0.1f)] float defaultSpeed = 9f;
    [SerializeField, Min(0.2f)] float defaultLifetimeSeconds = 4f;
    [SerializeField, Min(0.05f)] float defaultDamage = 12f;
    [SerializeField, Min(0f)] float minTravelBeforeHit = 0.35f;
    [Tooltip("弾コライダー半径の上限。見た目がある場合もこの値を超えない。")]
    [SerializeField, Min(0.05f)] float colliderRadius = 0.18f;
    [Tooltip("見た目半径に対する判定の比率（見た目より小さくするのが基本）。")]
    [SerializeField, Range(0.5f, 1.1f)] float colliderVisualMatch = 0.75f;
    [Tooltip("判定球を弾の前方へずらす距離（m）。0 で従来どおり原点。\n\n"
        + "見た目が原点から前へ長く伸びる弾（氷槍）は、判定を穂先へ置かないと"
        + "穂先が体を貫いてから数m遅れて当たる。")]
    [SerializeField, Min(0f)] float colliderForwardOffset;
    [SerializeField] bool applyKnockbackOnHit = true;
    [SerializeField, Min(0f)] float knockbackHorizontalLaunchSpeed = 9f;
    [SerializeField, Min(0f)] float knockbackVerticalLaunchSpeed = 2.5f;
    [SerializeField] GameObject arrowVisualPrefab;
    [SerializeField] Vector3 visualLocalEuler = Vector3.zero;
    [SerializeField] float visualScale = 0.55f;
    [SerializeField] SphereCollider hitCollider;

    [Header("山なり（放物線）")]
    [Tooltip("重力（m/s²）。<b>0 で従来どおりの直線</b>。既存の矢・火の弾は 0 のままなので挙動は変わらない。\n\n"
        + "0 より大きくすると、弾は撃たれた瞬間の速度から落ち始める放物線を描く。"
        + " 山なりの弾は<b>遅くて先が読める</b>ので、避けるのではなく"
        + "『どこに落ちるかを見て動く』攻撃になる。\n\n"
        + "投げ上げる速度は自分で計算しないこと ―― <see cref=\"LaunchBallistic\"/> に"
        + " 狙点と滞空時間を渡せば、必ずそこへ落ちる初速が解かれる。"
        + " 角度や速度から逆算しようとすると、届かない・飛び越すの調整が終わらなくなる。")]
    [SerializeField, Min(0f)] float arcGravity;

    [Tooltip("ON: 山なりのとき、弾の向きを毎フレーム進行方向へ合わせる。\n\n"
        + "OFF だと発射時の向きのまま落ちていくので、"
        + "頭を上げたまま真下へ降りてくる ―― 重さが消えて『浮いている玉』に見える。"
        + " 球形の見た目なら向きは関係ないので OFF でもよい。")]
    [SerializeField] bool arcAlignsToVelocity = true;

    [Header("着弾範囲")]
    [Tooltip("着弾点を中心にダメージを与える半径（m）。<b>0 で従来どおりの単体命中</b>。\n\n"
        + "0 より大きくすると、直撃していなくても着弾点の近くにいれば当たる。"
        + "山なりの弾は落下点が先に読めるので、単体命中だと"
        + "『落ちる直前に半歩ずれれば必ず避かる』になって読み合いにならない ――"
        + "範囲があって初めて『どこへ退くか』の判断が生まれる。\n\n"
        + "<b>予兆の輪と必ず同じ値にすること。</b>輪より広いと理不尽、"
        + "狭いと輪の中にいても当たらない ―― どちらも予兆が嘘になる。")]
    [SerializeField, Min(0f)] float areaRadius;

    [Tooltip("範囲ヒットのダメージ倍率。直撃と同じにするか、少し下げるか。")]
    [SerializeField, Range(0.1f, 2f)] float areaDamageMultiplier = 1f;

    [Tooltip("範囲攻撃が連続で当たらないようにする間隔（秒）。<b>全ての弾で共有する。</b>\n\n"
        + "個別に持つと、同時に落ちた複数の弾が同じフレームに重なって"
        + "一瞬で数発ぶんのダメージが入る。ノックバックで浮いている間に"
        + "もう一度当たるのも防ぐ。")]
    [SerializeField, Min(0f)] float areaHitCooldownSeconds = 0.6f;

    /// <summary>範囲ヒットの共有クールダウン。複数の弾がまとめて落ちても多重に当たらない。</summary>
    static float s_areaHitAllowedAt;

    [Header("着弾時の状態異常")]
    [Tooltip("ON: プレイヤーに当たったとき、直接ダメージに加えて状態異常を乗せる。\n\n"
        + "毒の刻みは <see cref=\"PlayerStatusAilmentController\"/> が持っている既定値を使うので、"
        + " カタログ資産を作らなくてもそのまま効く（レベル1で最大HPの1.5%/0.8秒 × 8秒、防御貫通）。")]
    [SerializeField] bool applyAilmentOnHit;

    [SerializeField] PlayerStatusAilmentKind ailmentKind = PlayerStatusAilmentKind.Poison;

    [Tooltip("状態異常のレベル。上げるほど刻みが速く・長くなる。")]
    [SerializeField, Min(1)] int ailmentLevel = 1;

    [Tooltip("ON: 弾が消えた理由を Console に出す。\n\n"
        + "「撃ったのに何も飛んでこない」を調べるための唯一の手段。"
        + "弾は静かに Destroy されるので、切り分けないと"
        + "『発射されていない』のか『出た瞬間に消えた』のかが区別できない。")]
    [SerializeField] bool logDespawnReason;
    /// <summary>発射した時刻。調査ログで「何秒生きたか」を出すのに使う。</summary>
    float flightStartedAt;


    [Header("飲めることの予告（吸引シャード）")]
    [Tooltip("ON: この弾が<b>渦で飲める</b>なら、飛んでいる間ずっと破片をまとわせる。\n\n"
        + "<b>敵の溜めだけに印を出しても伝わらなかった。</b>"
        + "印は発射した瞬間に消えるのに、プレイヤーが『吸うか避けるか』を決めるのは"
        + "飛んでいる1秒間 ―― 一番必要な瞬間に何も出ていなかった。"
        + "しかも印は敵の胸元にあり、プレイヤーが見ているのは飛んでくる弾のほう。\n\n"
        + "印は<b>脅威そのものに乗せて、脅威が消えるまで持たせる</b>。\n\n"
        + "飲めるかどうかは弾が自分で判定するので、"
        + "新しい魔力攻撃を足しても勝手に印が付く（付け忘れが起きない）。")]
    [SerializeField] bool showAbsorbableTellInFlight = true;

    [Tooltip("破片が湧く半径（m）。敵の体より小さくする ――"
        + "弾から遠いと、弾に付いている物として読まれない。")]
    [SerializeField, Range(0.2f, 3f)] float absorbableTellRadius = 0.85f;

    [Tooltip("破片が湧く間隔（秒）。飛んでいる間は短めにして密度を上げる。")]
    [SerializeField, Range(0.01f, 0.3f)] float absorbableTellInterval = 0.04f;

    /// <summary>この弾が飲める物として旗を立てているか。</summary>
    bool _absorbableRetained;

    [Header("吸収で奪われた時")]
    [Tooltip("ON: 弾がプレイヤーへ吸い込まれながら消える。OFF: その場で即座に消える。")]
    [UnityEngine.Serialization.FormerlySerializedAs("absorbIntoPlayerOnJustDodge")]
    [SerializeField] bool absorbIntoPlayerOnSuccess = true;
    [Tooltip("吸い込みにかける時間（秒）。スケール依存なので、"
        + "吸収スロー中はその分だけ実時間で長く見える。")]
    [SerializeField, Min(0.05f)] float absorbSeconds = 0.3f;
    [Tooltip("吸い込みの間、弾の見た目をどこまで縮めるか（0 で消える）。")]
    [SerializeField, Range(0f, 1f)] float absorbEndScale;

    [Header("音")]
    [Tooltip("飛んでいる間ずっと鳴らす。弾自身に AudioSource を付けるので、弾と一緒に消える。空なら無音。\n" +
             "複数の弾が重なると濁るので、音量は控えめ（0.2〜0.3）にすること。")]
    [SerializeField] AudioClip flightLoopClip;
    [SerializeField, Range(0f, 1f)] float flightLoopVolume = 0.22f;
    [Tooltip("この距離を超えると飛翔音が聞こえない。短めにすると弾が増えても煩くならない。")]
    [SerializeField, Min(1f)] float flightLoopMaxDistance = 16f;

    [Tooltip("壁など環境に当たって消える時。複数入れるとランダムで選ばれる。空なら無音。")]
    [SerializeField] AudioClip[] wallImpactClips;
    [Tooltip("プレイヤー・仲間に当たった時。複数入れるとランダムで選ばれる。空なら無音。")]
    [SerializeField] AudioClip[] hitImpactClips;
    [SerializeField, Range(0f, 1f)] float impactVolume = 0.85f;

    [Tooltip("着弾音の<b>下に敷く2枚目</b>。空なら1枚だけ鳴る。\n\n"
        + "1本の素材で「重い」と「濡れている」は両立しない ――"
        + "重さは低域、濡れは高域の細かい成分が担当するので、"
        + "どちらかに寄った素材を選ぶともう片方が必ず消える。"
        + "上に材質、下に質量、と分けて重ねる。")]
    [SerializeField] AudioClip[] impactLayerClips;

    [Tooltip("2枚目の音量。<b>1枚目より下に置くこと。</b>"
        + " 超えると主役が入れ替わって、何に当たったのか分からなくなる。")]
    [SerializeField, Range(0f, 1f)] float impactLayerVolume = 0.45f;
    [Tooltip("着弾音のピッチ幅。連続で当たった時の機械的な聞こえを防ぐ揺らぎ。\n\n"
        + "揺らぎを付けるのが本来の目的だが、<b>下限を 1 より大きく下げると音そのものが重くなる</b>。"
        + "低域が下へ伸びて尺も伸びるので、素材を替えずに『重い』と『粘る』を足せる。"
        + "泥や粘液の着弾は 0.6〜0.8 あたりまで落としてよい。")]
    [SerializeField, Range(0.4f, 1.5f)] float impactPitchMin = 0.94f;
    [SerializeField, Range(0.4f, 1.5f)] float impactPitchMax = 1.06f;

    AudioSource flightLoopSource;

    Transform dealerRoot;

    /// <summary>
    /// 発射時に撃った側から解決した貫通力。着弾時に DamageHitContext へ載せる。
    /// 弓と杖は殴らない武器なので、この経路を通さないと貫通が完全に死ぬ。
    /// </summary>
    float penetration;
    Rigidbody body;
    Vector3 velocity;
    float damage;
    float expireAt;
    float traveled;
    bool hitConsumed;
    bool _shaftChecked;
    GameObject spawnedVisual;

    string stealAttackId;

    public Collider ThreatCollider => hitCollider;
    /// <summary>発射した敵ルート。弾が別ルート配下に付け替えられても保持する。</summary>
    public Transform DealerRoot => dealerRoot;

    /// <summary>
    /// この弾を撃った攻撃の attackId（吸収のスキル奪取用）。
    /// 飛翔中に敵側の ActiveAttackId は硬直終了で消えてしまうため、弾自身が持ち歩く。
    /// 未設定なら従来どおり敵の ActiveAttackId にフォールバックする。
    /// </summary>
    public string StealAttackId => stealAttackId;
    public bool IsThreatActive => isActiveAndEnabled && !hitConsumed && traveled >= minTravelBeforeHit * 0.5f;

    // スペルイーターの大輪「渦」（2026-11-13 夜）: 口へ引き寄せられている間は、まっすぐ口へ向かう（曲線・山なりも止める）
    Vector3 _pullPoint;
    float _pullSpeed, _pullUntil = -1f;
    /// <summary>この先 0.1 秒、point へ引き寄せる（毎フレーム呼ばれる前提）。</summary>
    public void PullToward(Vector3 point, float speed)
    {
        _pullPoint = point;
        _pullSpeed = speed;
        _pullUntil = Time.time + 0.1f;
    }
    bool IsPulled => Time.time < _pullUntil;

    public static void CopyActiveThreats(List<EnemyRangedProjectile> destination)
    {
        destination.Clear();
        for (int i = s_activeThreats.Count - 1; i >= 0; i--)
        {
            EnemyRangedProjectile projectile = s_activeThreats[i];
            if (projectile == null)
            {
                s_activeThreats.RemoveAt(i);
                continue;
            }

            if (projectile.IsThreatActive)
                destination.Add(projectile);
        }
    }

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        EnsureHitCollider();
    }

    void OnDisable() => UpdateThreatRegistry(false);

    void OnDestroy()
    {
        if (logDespawnReason && Application.isPlaying)
        {
            Debug.Log($"[{nameof(EnemyRangedProjectile)}] 消滅: 生存={Time.time - flightStartedAt:0.00}s "
                + $"飛距離={traveled:0.00}m 位置={transform.position} "
                + $"当たった扱い={hitConsumed} 親={(transform.parent != null ? transform.parent.name : "なし")} "
                + $"親が有効={(transform.parent == null || transform.parent.gameObject.activeInHierarchy)}", this);
        }

        UpdateThreatRegistry(false);
        if (spawnedVisual != null && Application.isPlaying)
            Destroy(spawnedVisual);
        DestroyLandingMarker();
    }


    /// <summary>
    /// OFF: 見た目プレハブの発光を底上げしない。自前で光り方を作り込んだ弾（加算の粒・線）に使う。
    /// 底上げは『Emission を base × 4.5 に上書き』なので、加算の見た目に掛けると真っ白に飛ぶ。
    /// <see cref="ConfigureVisualPrefab"/> より先に呼ぶこと。
    /// </summary>
    public void ConfigureVisualEmissionBoost(bool enabled) => boostVisualEmission = enabled;

    bool boostVisualEmission = true;

    public void ConfigureVisualPrefab(GameObject visualPrefab, float scale = -1f)
    {
        arrowVisualPrefab = visualPrefab;
        if (scale > 0.01f)
            visualScale = scale;
    }

    public void ConfigureColliderRadius(float radius)
    {
        if (radius > 0.01f)
            colliderRadius = radius;
    }

    /// <summary>判定球を前方へずらす。Launch より先に呼ぶこと。</summary>
    public void ConfigureColliderForwardOffset(float offset) => colliderForwardOffset = Mathf.Max(0f, offset);

    // ── 見た目の大きさで体に当たる（2026-11-18 本人「ファイアボールがプレイヤーをよくすり抜ける」）──
    //
    // ウィザードの火球は、見た目の芯が半径 約 1m あるのに、当たりの球は半径 0.375m だった
    // （見た目は boltVisualScale 3.75 × 溜め 1.76 倍。当たりは最初のレンダラーの大きさ × 0.75 で頭打ち）。
    // 体の横 0.4〜1.2m を通る火球は、炎が体を包んでいるのに当たらない ＝ すり抜けて見える。
    // 当たりの球そのものを大きくすると、床や壁に早く触れて着弾点の手前で潰れる（輪の外なので判定も出ない）。
    // そこで、壁・床に使う球は小さいまま、<b>プレイヤーの体との当たりだけ</b>をこの半径で見る。
    float _bodyContactRadius;

    /// <summary>プレイヤーの体に当たる半径（m）。当たりの球より大きい時だけ効く。0 で使わない。</summary>
    public void ConfigureBodyContactRadius(float radius) => _bodyContactRadius = Mathf.Max(0f, radius);

    static CharacterController s_bodyContactPlayer;

    /// <summary>
    /// 弾の中心がプレイヤーの体（CharacterController のカプセル）から <see cref="_bodyContactRadius"/> 以内なら、体に触れた扱いにする。
    /// 口を開けている間（吸収の受付中）は使わない ―― 口へ入るはずの弾を、手前で当てない。
    /// </summary>
    bool TryBodyContact()
    {
        if (_bodyContactRadius <= 0.01f || hitConsumed || _envDestroyed || traveled < minTravelBeforeHit)
            return false;
        float own = hitCollider != null ? hitCollider.radius * Mathf.Abs(transform.lossyScale.x) : 0f;
        if (_bodyContactRadius <= own)
            return false;
        if (PlayerAbsorbState.HasAbsorbBox && PlayerAbsorbState.IsAbsorbWindowActive())
            return false;

        if (s_bodyContactPlayer == null)
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            s_bodyContactPlayer = playerObject != null ? playerObject.GetComponent<CharacterController>() : null;
            if (s_bodyContactPlayer == null)
                return false;
        }
        CharacterController cc = s_bodyContactPlayer;
        if (!cc.enabled || !cc.gameObject.activeInHierarchy)
            return false;

        // カプセルの芯（線分）の上で、弾の中心にいちばん近い点
        Vector3 mid = cc.transform.TransformPoint(cc.center);
        float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
        Vector3 center = HitCenter;
        Vector3 nearest = new Vector3(mid.x, Mathf.Clamp(center.y, mid.y - half, mid.y + half), mid.z);
        float reach = _bodyContactRadius + cc.radius;
        if ((nearest - center).sqrMagnitude > reach * reach)
            return false;

        // 壁や柱ごしには当てない
        if (!CombatLineOfSightUtility.HasClearLineOfSight(center, nearest, dealerRoot, cc.transform, Physics.DefaultRaycastLayers))
            return false;

        OnTriggerEnter(cc);
        return hitConsumed;
    }

    /// <summary>判定球の中心（ワールド）。着弾点・範囲ダメージ・着弾演出はここを基準にする。</summary>
    Vector3 HitCenter => hitCollider != null
        ? hitCollider.transform.TransformPoint(hitCollider.center)
        : transform.position;

    /// <summary>
    /// 弾の音を撃った側から差し込む。
    ///
    /// ウィザードの火の弾のように、prefab ではなく実行時の AddComponent で作られる弾は
    /// SerializeField の値を持てない。そういう弾のために、呪文側が持っている音を渡す口を開けている。
    /// 弓のように prefab で組んである弾は、これを呼ばなければインスペクタの設定がそのまま残る。
    /// null / 空を渡した項目は上書きしない。
    /// </summary>
    /// <summary>着弾音の2枚目を撃つ側から差し込む。理由は <see cref="PlayImpactLayer"/>。</summary>
    public void ConfigureImpactLayer(AudioClip[] clips, float volume = -1f)
    {
        if (clips != null && clips.Length > 0)
            impactLayerClips = clips;
        if (volume >= 0f)
            impactLayerVolume = Mathf.Clamp01(volume);
    }

    /// <summary>
    /// 着弾音のピッチ幅を撃つ側から差し込む。
    /// 1 より下げると重く・長くなるので、粘る物の着弾はここで作る。
    /// </summary>
    public void ConfigureImpactPitch(float min, float max)
    {
        impactPitchMin = Mathf.Clamp(min, 0.4f, 1.5f);
        impactPitchMax = Mathf.Clamp(max, impactPitchMin, 1.5f);
    }

    public void ConfigureAudio(
        AudioClip flightLoop,
        AudioClip[] wallImpacts,
        AudioClip[] hitImpacts,
        float loopVolume = -1f,
        float impactVol = -1f)
    {
        if (flightLoop != null)
            flightLoopClip = flightLoop;
        if (wallImpacts != null && wallImpacts.Length > 0)
            wallImpactClips = wallImpacts;
        if (hitImpacts != null && hitImpacts.Length > 0)
            hitImpactClips = hitImpacts;
        if (loopVolume >= 0f)
            flightLoopVolume = Mathf.Clamp01(loopVolume);
        if (impactVol >= 0f)
            impactVolume = Mathf.Clamp01(impactVol);
    }

    /// <summary>
    /// 吸収で奪えるスキルを引くための attackId を弾に持たせる。
    /// EnemySkillRewardOnDeath.stealSkills[] のキーと一致させること。
    /// </summary>
    public void ConfigureStealAttackId(string attackId)
    {
        stealAttackId = attackId;
    }

    /// <summary>
    /// 山なりに飛ばす設定を撃つ側から差し込む。
    /// 実行時 AddComponent で作られる弾は SerializeField の値を持てないので、その口。
    /// 0 を渡すと直線に戻る。
    /// </summary>
    public void ConfigureArc(float gravity, bool alignToVelocity = true)
    {
        arcGravity = Mathf.Max(0f, gravity);
        arcAlignsToVelocity = alignToVelocity;
    }

    /// <summary>
    /// 消えた理由のログを撃つ側から入れる。実行時 AddComponent で作られる弾は
    /// SerializeField の値を持てないので、その口。
    /// </summary>
    public void ConfigureDespawnLog(bool enabled)
    {
        logDespawnReason = enabled;
    }

    /// <summary>着弾時に乗せる状態異常を撃つ側から差し込む。</summary>
    /// <summary>当たった相手に付ける冷えの段数（FrostStatus）。0 なら付けない。氷槍が使う。</summary>
    int frostChillOnHit;

    /// <summary>当たると冷えが付く弾にする（2 段で凍結）。ダメージの後に付ける。</summary>
    public void ConfigureFrostChill(int stacks) => frostChillOnHit = Mathf.Max(0, stacks);

    /// <summary>
    /// 一斉射の印。同じ印の弾は、何本吸っても奪えるのは 1 回だけ（PlayerSkillAbsorbSteal が見る）。
    /// </summary>
    public object StealVolleyToken { get; private set; }

    public void ConfigureStealVolley(object token) => StealVolleyToken = token;

    static readonly System.Collections.Generic.List<object> s_spentVolleys = new();

    /// <summary>この一斉射からまだ奪っていなければ true を返して「奪った」と記録する。</summary>
    public static bool TryConsumeStealVolley(object token)
    {
        if (token == null)
            return true;
        if (s_spentVolleys.Contains(token))
            return false;
        s_spentVolleys.Add(token);
        if (s_spentVolleys.Count > 32)
            s_spentVolleys.RemoveAt(0);
        return true;
    }

    public void ConfigureAilment(PlayerStatusAilmentKind kind, int level = 1)
    {
        applyAilmentOnHit = true;
        ailmentKind = kind;
        ailmentLevel = Mathf.Max(1, level);
    }

    public void Launch(Transform dealer, Vector3 worldDirection, float launchDamage, float speed = -1f, float lifetimeSeconds = -1f)
    {
        float useSpeed = speed > 0.01f ? speed : defaultSpeed;

        Vector3 dir = worldDirection;

        // 直線の弾は今までどおり水平に潰す。矢も火の弾もこの前提で調整されている。
        // 山なりのときだけ上下を残す ―― 潰すと投げ上げが消えて、
        // 撃った瞬間から落ちるだけの弾になる。
        if (arcGravity <= 0f)
            dir.y = 0f;

        if (dir.sqrMagnitude < 1e-6f)
            dir = dealer != null ? dealer.forward : transform.forward;
        else
            dir.Normalize();

        BeginFlight(dealer, dir * useSpeed, launchDamage, lifetimeSeconds);
    }

    /// <summary>
    /// 直線の弾を<b>上下も残して</b>撃つ。
    ///
    /// <see cref="Launch"/> は直線の弾を水平に潰す（地上の敵はその前提で調整されている）。
    /// 宙に浮いた敵（見張り）が撃ち下ろすときに潰すと、弾が頭上を素通りするので、こちらを使う。
    /// </summary>
    public void LaunchDirect(Transform dealer, Vector3 worldDirection, float launchDamage, float speed = -1f, float lifetimeSeconds = -1f)
    {
        float useSpeed = speed > 0.01f ? speed : defaultSpeed;
        Vector3 dir = worldDirection;
        if (dir.sqrMagnitude < 1e-6f)
            dir = dealer != null ? dealer.forward : transform.forward;
        else
            dir.Normalize();

        BeginFlight(dealer, dir * useSpeed, launchDamage, lifetimeSeconds);
    }

    /// <summary>
    /// 狙点へ<b>必ず落ちる</b>初速を解いて撃つ。山なり専用。
    ///
    /// <b>角度と速度からの逆算はしない。</b>それをやると、遠いと届かず近いと飛び越すので、
    /// 距離ごとに速度を調整する終わらない作業になる。滞空時間を決め打ちにして
    /// そこから初速を解けば、<b>どの距離でも同じ秒数で落ちてくる</b> ――
    /// プレイヤーから見た猶予が距離で変わらないので、読みの技として成立する。
    ///
    ///   v = (狙点 - 発射点) / T + (1/2) g T · up
    ///
    /// この形は必ず解を持つ（届かない距離が存在しない）。
    /// 遠い相手ほど自動的に高く・速く投げ上がる。
    /// </summary>
    /// <param name="flightSeconds">
    /// 落ちるまでの秒数。<b>これが技の難易度そのもの</b> ――
    /// 短いほど反応の技に、長いほど位置取りの技になる。
    /// </param>
    public void LaunchBallistic(
        Transform dealer,
        Vector3 targetPoint,
        float launchDamage,
        float flightSeconds,
        float gravity = -1f,
        float lifetimeSeconds = -1f)
    {
        if (gravity > 0.01f)
            arcGravity = gravity;
        if (arcGravity <= 0f)
            arcGravity = 18f;

        float t = Mathf.Max(0.15f, flightSeconds);
        Vector3 delta = targetPoint - transform.position;
        Vector3 launchVelocity = delta / t + 0.5f * arcGravity * t * Vector3.up;

        // 寿命は滞空時間より必ず長く取る。ぴったりだと、着弾する寸前のフレームで
        // 期限切れになって「当たったのに消えた」が起きる。
        float useLifetime = lifetimeSeconds > 0.01f ? lifetimeSeconds : t * 2f + 1f;

        BeginFlight(dealer, launchVelocity, launchDamage, useLifetime);
    }

    /// <summary>
    /// 初速が決まったあとの共通処理。直線と山なりで分かれるのは速度の作り方だけなので、
    /// 登録・見た目・音・コライダーはここに1本化する。
    /// </summary>
    void BeginFlight(Transform dealer, Vector3 launchVelocity, float launchDamage, float lifetimeSeconds)
    {
        // 発射した敵本体を保持する（.root だとダンジョン親になり、別敵へワープする）
        dealerRoot = dealer != null ? dealer : transform;
        damage = Mathf.Max(0.05f, launchDamage > 0.01f ? launchDamage : defaultDamage);
        penetration = ResolveDealerPenetration();

        velocity = launchVelocity;
        expireAt = Time.time + (lifetimeSeconds > 0.01f ? lifetimeSeconds : defaultLifetimeSeconds);
        traveled = 0f;
        hitConsumed = false;

        // 発射時の1回だけは transform に直接書いてよい（まだ MovePosition を積んでいない）。
        if (velocity.sqrMagnitude > 1e-6f)
            transform.rotation = BuildTravelRotation(velocity);

        SpawnVisual();
        StartFlightLoop();
        EnsureHitCollider();
        hitCollider.enabled = true;
        // 予兆の輪へ落ちる弾が床で止まる設定なら、着弾点を判定球が床に触れない高さへ上げ、向きも合わせ直す。
        // まだ MovePosition を積んでいないので transform に直接書いてよい。
        if (RaiseLandingPointAboveFloor() && velocity.sqrMagnitude > 1e-6f)
            transform.rotation = BuildTravelRotation(velocity);
        UpdateThreatRegistry(true);
        TryBeginAbsorbableTell();

        flightStartedAt = Time.time;
        if (logDespawnReason)
        {
            Debug.Log($"[{nameof(EnemyRangedProjectile)}] 発射: 位置={transform.position} "
                + $"速度={velocity.magnitude:0.0} 寿命={expireAt - Time.time:0.00}s "
                + $"判定半径={(hitCollider != null ? hitCollider.radius : -1f):0.000} "
                + $"見た目={(spawnedVisual != null ? spawnedVisual.name : "なし")}", this);
        }

        if (body == null)
            body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    }

    /// <summary>
    /// 範囲攻撃の設定を撃つ側から差し込む。半径 0 で単体命中に戻る。
    /// </summary>
    public void ConfigureAreaOfEffect(float radius, float damageMultiplier = 1f)
    {
        areaRadius = Mathf.Max(0f, radius);
        areaDamageMultiplier = Mathf.Clamp(damageMultiplier, 0.1f, 2f);
    }

    // ── 曲線経路で飛ぶ（任意。撃ち手が SetBezierPath を呼んだ弾だけ） ──────────────
    // 呼ばれなければ従来どおりの直進（矢・火の弾は何も変わらない）。

    BezierFlightPath _path;

    /// <summary>向きを毎フレーム進行方向へ合わせるか（山なりの弾、または曲線経路の弾）。</summary>
    bool AlignsRotationToVelocity => _path.IsActive || (arcGravity > 0f && arcAlignsToVelocity);

    /// <summary>
    /// 弾を3次ベジェ曲線に沿って飛ばす（氷槍の弧）。<b>Launch / LaunchDirect の後</b>に呼ぶ
    /// （始点は呼んだ時点の位置、速さは Launch で渡した値）。
    /// 終点を過ぎたら、終点での向きへそのまま直進する。曲線の式はプレイヤーの槍と共通（<see cref="BezierFlightPath"/>）。
    ///
    /// <see cref="ConfigureLandAtPoint"/> と併用するときは、<b>穂先</b>（判定球）が着弾点に着くように
    /// 終点を決めること（<see cref="BezierFlightPath.TryBuildRandomArc"/> の tipOffset）。
    /// </summary>
    public void SetBezierPath(Vector3 control1, Vector3 control2, Vector3 endPoint)
    {
        if (velocity.sqrMagnitude < 1e-6f
            || !BezierFlightPath.TryCreate(
                transform.position, control1, control2, endPoint, velocity.magnitude, out _path))
        {
            _path = default;
            return;
        }

        velocity = _path.InitialHeading * velocity.magnitude;

        // 発射直後の1回だけは transform に直接書いてよい（まだ MovePosition を積んでいない）。
        // 以降は FixedUpdate が body.MoveRotation で向きを更新する。
        transform.rotation = BuildTravelRotation(velocity);
    }

    public bool HasAreaOfEffect => areaRadius > 0.01f;

    // ── 予兆どおりの着弾（2026-10-03 自分「予兆どおりに攻撃判定を作って、着弾地点に氷を生やす」）──
    //
    // 途中で体に触れても当たらない。決めておいた着弾点まで飛んで、そこで<b>予兆の輪の中だけ</b>に当たる。
    // 輪を見て逃げた人は当たらず、輪に残った人だけが当たる ―― 輪がそのまま判定になる。
    bool _landsAtPoint;
    Vector3 _landingPoint;
    Vector3 _landingAreaCenter;
    GameObject _landingMarker;
    System.Action<Vector3, Vector3> _onLanded;

    /// <summary>
    /// 着弾点を決めて撃つ。<paramref name="landingPoint"/> に穂先が届いたら、
    /// <paramref name="areaCenter"/> を中心に範囲ダメージ（半径は <see cref="ConfigureAreaOfEffect"/>）。
    /// <paramref name="marker"/> は着弾まで地面に残す予兆（着弾・吸収・消滅で一緒に消す）。
    /// <paramref name="onLanded"/>(着弾点, 輪の中心) は着弾の演出（氷を生やすなど）。
    /// </summary>
    public void ConfigureLandAtPoint(Vector3 landingPoint, Vector3 areaCenter, GameObject marker, System.Action<Vector3, Vector3> onLanded)
    {
        _landsAtPoint = true;
        _landingPoint = landingPoint;
        _landingAreaCenter = areaCenter;
        _landingMarker = marker;
        _onLanded = onLanded;
    }

    static readonly RaycastHit[] s_floorProbeHits = new RaycastHit[16];

    /// <summary>
    /// 予兆の輪へ落ちる弾（<see cref="ConfigureLandAtPoint"/>）が床で止まる設定（<see cref="ConfigureStopOnFloor"/>）のとき、
    /// 着弾点を「判定球がちょうど床に着く高さ」まで上げる。上げたら true。
    ///
    /// 着弾点が球の半径より低い（輪の床すれすれ）と、球は輪へ届く前に床へ触れて止まる。
    /// 止まった場所が輪の外なら判定なし ―― 火の弾（判定半径 0.4m 前後）は 8m 先の輪に対して
    /// 2〜3m 手前で床に触れていたので、棒立ちの相手にも当たらなかった（2026-10-25 本人「棒立ちしてても当たらない」）。
    /// 氷槍のように床で止まらない弾（床をすり抜けて輪まで届く）は変えない。
    /// </summary>
    bool RaiseLandingPointAboveFloor()
    {
        if (!_landsAtPoint || !_stopOnFloor || hitCollider == null)
            return false;

        float radius = hitCollider.radius * Mathf.Abs(transform.lossyScale.x);
        float floorY = _landingPoint.y;
        Vector3 probe = _landingPoint + Vector3.up * 1.5f;
        int count = Physics.RaycastNonAlloc(probe, Vector3.down, s_floorProbeHits, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = s_floorProbeHits[i];
            if (hit.collider == null || hit.distance >= best)
                continue;
            if (dealerRoot != null && hit.collider.transform.IsChildOf(dealerRoot))
                continue;
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(hit.collider))
                continue;
            best = hit.distance;
            floorY = hit.point.y;
        }

        float minY = floorY + radius + 0.05f;
        if (_landingPoint.y >= minY)
            return false;

        _landingPoint.y = minY;

        // 発射の向きも、上げた着弾点へ向け直す（曲線経路の弾は経路側が向きを決めるので触らない）。
        Vector3 to = _landingPoint - HitCenter;
        if (!_path.IsActive && to.sqrMagnitude > 1e-4f && velocity.sqrMagnitude > 1e-6f)
            velocity = to.normalized * velocity.magnitude;

        if (logDespawnReason)
            Debug.Log($"[{nameof(EnemyRangedProjectile)}] 着弾点を床の上へ {minY - floorY:0.00}m 上げた（判定半径 {radius:0.00}）", this);
        return true;
    }

    void LandAtPoint(Vector3 point)
    {
        // 見た目と着弾演出を着弾点へ揃える（穂先 = HitCenter がちょうど着弾点に来るように）。
        transform.position += point - HitCenter;

        PlayImpactSfx(wallImpactClips, point);
        ApplyAreaDamage(_landingAreaCenter, ignoreSharedCooldown: true);
        SpawnImpactBurst();
        try { _onLanded?.Invoke(point, _landingAreaCenter); }
        catch (System.Exception e) { Debug.LogException(e, this); }
        _onLanded = null;
        DestroyLandingMarker();
        ConsumeHit();
    }

    void DestroyLandingMarker()
    {
        if (_landingMarker != null && Application.isPlaying)
            Destroy(_landingMarker);
        _landingMarker = null;
    }

    /// <summary>
    /// 着弾点の周囲にダメージを与える。
    ///
    /// <b>距離で判定し、OverlapSphere は使わない。</b>
    /// プレイヤーは複数のヒットボックスを持っているので、球で拾うと
    /// 同じ相手を何度も数えることになる。相手は1人だと分かっているので、
    /// 直接引いて距離を測るほうが速くて正確。
    ///
    /// <b>判定用のコライダーを一時的に置くのは省略できない。</b>
    /// 吸収・パリィは「何を吸収したか」をコライダーで解決するので、
    /// これが無いと<b>吸収しようのないダメージ</b>になる。
    /// </summary>
    /// <param name="directContact">
    /// 弾のコライダーが<b>相手の体に直接触れた</b>場合。
    ///
    /// このときは<b>半径も共有クールダウンも見ない</b>。どちらも
    /// 「着弾点の周りにいたか」を見るための仕組みで、
    /// 直撃したかどうかを決めるためのものではない。
    ///
    /// <b>半径を見ると壊れる理由。</b>弾のコライダーが太いと、
    /// 体に触れているのに<b>中心間距離が範囲半径を超える</b>。
    /// 融合した氷槍はコライダー 1.00m なので接触は中心間 約 1.40m、
    /// 一方で予兆の輪は 1.40m ―― ちょうど境界に乗っていて、
    /// 「当たったのにダメージが入らない」がコイントスで起きていた。
    ///
    /// <b>クールダウンを見ない理由。</b>あれは「同時に落ちた複数の弾が
    /// まとめて入る」を防ぐもので、狙って飛んできた1発の直撃を
    /// 黙って飲み込むためのものではない（他の敵が直前に撃っていると消える）。
    /// </param>
    void ApplyAreaDamage(Vector3 center, bool directContact = false, bool ignoreSharedCooldown = false)
    {
        if (!HasAreaOfEffect)
            return;

        // 共有クールダウン。同時に落ちた弾がまとめて当たるのと、
        // ノックバックで浮いている間の追い討ちを防ぐ。
        if (!directContact && !ignoreSharedCooldown && Time.time < s_areaHitAllowedAt)
            return;

        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        if (playerObject == null)
            return;

        Health playerHealth = playerObject.GetComponentOrNull<Health>()
            ?? playerObject.GetComponentInParent<Health>()
            ?? playerObject.GetComponentInChildren<Health>(true);
        if (playerHealth == null || playerHealth.IsDead)
            return;

        // 足元で測る。transform.position は原点の取り方が相手次第なので、
        // 胸の高さを基準にすると同じ半径でも当たり方が変わる。
        Vector3 playerPoint = playerObject.transform.position;
        if (playerObject.TryGetComponent(out CharacterController cc))
        {
            playerPoint = playerObject.transform.TransformPoint(cc.center);
            playerPoint.y -= cc.height * 0.5f;
        }

        playerPoint.y = center.y;
        // 直撃は距離で落とさない。体に触れたのは物理側が既に答えを出している。
        if (!directContact && (playerPoint - center).sqrMagnitude > areaRadius * areaRadius)
            return;

        float amount = Mathf.Max(1f, damage * areaDamageMultiplier);

        SphereCollider threat = CreateAreaThreatCollider(center);
        var gateCtx = new PlayerDamageHitContext
        {
            Channel = PlayerDamageChannel.AreaEffect,
            Target = playerHealth,
            DealerRoot = dealerRoot,
            Source = this,
            ThreatCollider = threat,
            DamageAmount = amount,
            ApplyKnockback = applyKnockbackOnHit,
        };

        if (!PlayerDamageReceiveGate.ShouldAcceptDamage(in gateCtx, out _))
        {
            if (threat != null)
                Destroy(threat.gameObject);
            return;
        }

        s_areaHitAllowedAt = Time.time + areaHitCooldownSeconds;

        float beforeHp = playerHealth.CurrentHealth;
        playerHealth.TakeDamage(
            amount,
            DamageHitContext.AtPoint(center, -1, dealerRoot).WithPenetration(penetration));

        float dealt = Mathf.Max(0f, beforeHp - playerHealth.CurrentHealth);
        Vector3 from = dealerRoot != null ? dealerRoot.position : center;
        PlayerHitImpact.Report(playerHealth.transform.position, from, dealt);

        if (applyAilmentOnHit && !playerHealth.IsDead)
        {
            if (ailmentKind == PlayerStatusAilmentKind.Burn) FireBurn.Apply(playerHealth, dealerRoot);   // 火傷は炎タイプなら付かない（2026-11-16）
            else PlayerStatusAilments.Apply(ailmentKind, playerHealth.gameObject, ailmentLevel);
        }

        if (frostChillOnHit > 0 && !playerHealth.IsDead)
            FrostStatus.ApplyChill(playerHealth.gameObject, frostChillOnHit);

        if (applyKnockbackOnHit)
            TryApplyKnockback(playerHealth.transform);

        // 判定コライダーは弾より長生きさせる。弾はこの直後に消えるので
        // 子にすると一緒に落ちて、吸収の解決が間に合わない。
        if (threat != null)
            Destroy(threat.gameObject, 0.4f);
    }

    SphereCollider CreateAreaThreatCollider(Vector3 center)
    {
        var go = new GameObject("SludgeAreaThreat");
        go.transform.position = center + Vector3.up * 0.2f;
        var sphere = go.AddComponent<SphereCollider>();
        sphere.isTrigger = true;
        sphere.radius = areaRadius;
        return sphere;
    }

    /// <summary>
    /// 弾に載っている演出に「消えた」と伝える。
    ///
    /// 何を撒くかは演出側が決める（<see cref="ProjectileImpactVfx"/>）。
    /// ここで種類ごとの分岐を書き始めると、矢もファイアボルトも運ぶ共有部品が
    /// 弾の種類ぶんだけ太っていく。
    /// </summary>
    System.Action<Vector3, bool> _onResolved;
    bool _resolvedRaised;

    /// <summary>
    /// 弾の結末（当たった・壁で潰れた・渦に飲まれた）を1回だけ受け取る。
    /// 撃った瞬間に決め打ちで出した演出は、飲まれた弾にも「当たった絵」を出してしまうので、結末が決まってから出させる。
    /// bool = 渦に飲まれたか。
    /// </summary>
    public void ConfigureResolvedCallback(System.Action<Vector3, bool> callback) => _onResolved = callback;

    void RaiseResolved(Vector3 point, bool absorbed)
    {
        if (_resolvedRaised)
            return;
        _resolvedRaised = true;
        System.Action<Vector3, bool> cb = _onResolved;
        _onResolved = null;
        cb?.Invoke(point, absorbed);
    }

    void SpawnImpactBurst()
    {
        RaiseResolved(HitCenter, false);
        var vfx = GetComponentInChildren<ProjectileImpactVfx>(true);
        if (vfx == null)
            return;

        Vector3 incoming = velocity.sqrMagnitude > 1e-6f
            ? velocity.normalized
            : transform.forward;

        vfx.PlayImpact(HitCenter, incoming);
    }

    /// <summary>
    /// この弾が渦で飲めるなら、飛んでいる間ずっと破片をまとわせる。
    ///
    /// <b>判定はここでやる。</b>撃つ側に「印を出せ」と指示させる形にすると、
    /// 新しい魔力攻撃を足した人が必ずどこかで指示を書き忘れて、
    /// 飲めるのに印が出ない弾ができる ―― そのぶんルールが嘘になる。
    /// 飲めるかどうかを知っているのは弾自身（attackId を持ち歩いている）なので、
    /// ここで自分に問い合わせるのが一番ずれない。
    ///
    /// 見た目と音は敵側の設定をそのまま引き継ぐ。弾だけ色が違うと、
    /// 溜めで見せた物と飛んできた物が別物として読まれる。
    /// </summary>
    void TryBeginAbsorbableTell()
    {
        if (!showAbsorbableTellInFlight || dealerRoot == null)
            return;

        if (!EnemySkillRewardOnDeath.AttackCarriesAbsorbableMagic(
                dealerRoot, stealAttackId, out _, out _))
        {
            return;
        }

        AbsorbableThreatSignal.Retain(this);
        _absorbableRetained = true;

        Color color = new(0.55f, 0.80f, 1f, 1f);
        AudioClip clip = null;
        float volume = 0.22f;

        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(dealerRoot);
        if (reward != null)
        {
            if (!reward.ShowsAbsorbableTell)
                return;

            color = reward.AbsorbableTellColor;
            clip = reward.AbsorbableTellClip;
            volume = reward.AbsorbableTellVolume * 0.7f;   // 飛翔中は控えめに
        }

        EnemyAbsorbableShardTell.Begin(
            transform, Vector3.zero, color,
            clip, volume, 0.5f,
            absorbableTellRadius, absorbableTellInterval);
    }

    void ReleaseAbsorbableTell()
    {
        if (!_absorbableRetained)
            return;

        _absorbableRetained = false;
        AbsorbableThreatSignal.Release(this);
    }

    void EnsureHitCollider()
    {
        if (hitCollider == null)
            hitCollider = GetComponent<SphereCollider>();

        if (hitCollider == null)
            hitCollider = gameObject.AddComponent<SphereCollider>();

        // 旧 Capsule が残っていれば無効化（二重判定防止）
        CapsuleCollider capsule = GetComponent<CapsuleCollider>();
        if (capsule != null && capsule != (Collider)hitCollider)
            capsule.enabled = false;

        hitCollider.isTrigger = true;
        hitCollider.center = Vector3.forward * colliderForwardOffset;
        hitCollider.radius = ResolveColliderRadius();
    }

    float ResolveColliderRadius()
    {
        float maxRadius = Mathf.Max(0.05f, colliderRadius);
        if (spawnedVisual == null)
            return maxRadius;

        // bounds はワールド空間。発光で見た目を大きくしても判定は maxRadius で頭打ち。
        Renderer renderer = spawnedVisual.GetComponentInChildren<Renderer>(true);
        if (renderer == null)
            return maxRadius;

        Vector3 extents = renderer.bounds.extents;
        float visualRadius = (extents.x + extents.y + extents.z) / 3f;
        float matched = visualRadius * Mathf.Clamp(colliderVisualMatch, 0.5f, 1.1f);
        return Mathf.Clamp(matched > 0.01f ? matched : maxRadius, 0.05f, maxRadius);
    }

    /// <summary>飛翔ループを弾自身に持たせる（弾が消えれば音も消える）。</summary>
    void StartFlightLoop()
    {
        if (flightLoopClip == null || flightLoopVolume <= 0.0001f)
            return;

        if (flightLoopSource == null)
            flightLoopSource = gameObject.AddComponent<AudioSource>();

        GameAudioRouter.RouteAsSfxIfUnset(flightLoopSource);

        flightLoopSource.clip = flightLoopClip;
        flightLoopSource.loop = true;
        flightLoopSource.volume = flightLoopVolume;
        flightLoopSource.playOnAwake = false;
        flightLoopSource.spatialBlend = 1f; // 完全な 3D。弾がどこを飛んでいるか方向で分かるように
        flightLoopSource.dopplerLevel = 0.2f;
        flightLoopSource.rolloffMode = AudioRolloffMode.Linear;
        flightLoopSource.minDistance = 1f;
        flightLoopSource.maxDistance = flightLoopMaxDistance;
        flightLoopSource.Play();
    }

    /// <summary>
    /// 着弾音を鳴らす。弾自身はこの直後に消えるので、弾の AudioSource ではなく
    /// <see cref="CombatOneShotAudio"/> の使い捨て再生に逃がす（消滅で音が切れないように）。
    /// </summary>
    void PlayImpactSfx(AudioClip[] clips, Vector3 position)
    {
        if (clips != null && clips.Length > 0)
        {
            AudioClip clip = clips.Length == 1 ? clips[0] : clips[Random.Range(0, clips.Length)];
            if (clip != null)
                CombatOneShotAudio.PlayAtPoint(clip, position, impactVolume, impactPitchMin, impactPitchMax);
        }

        PlayImpactLayer(position);
    }

    /// <summary>
    /// 着弾音の<b>下に敷く2枚目</b>。
    ///
    /// <b>1本の素材で「重い」と「濡れている」は両立しない。</b>
    /// 重さは低域が担当し、濡れは高域の細かい成分が担当するので、
    /// どちらかに寄った素材を選ぶともう片方が必ず消える ――
    /// 重い音だけにすると石が落ちた音になり、濡れた音だけにすると軽くなる。
    ///
    /// 2枚重ねると、下の層が質量を、上の層が材質を言う。
    /// ドレインホールの吸収音が重低音と鋭い一撃を別レイヤーで持っているのと同じ理屈で、
    /// 混ぜずに分けておくと、片方を差し替えてももう片方の役割が壊れない。
    /// </summary>
    void PlayImpactLayer(Vector3 position)
    {
        if (impactLayerClips == null || impactLayerClips.Length == 0 || impactLayerVolume <= 0.001f)
            return;

        AudioClip clip = impactLayerClips.Length == 1
            ? impactLayerClips[0]
            : impactLayerClips[Random.Range(0, impactLayerClips.Length)];
        if (clip == null)
            return;

        CombatOneShotAudio.PlayAtPoint(clip, position, impactLayerVolume, impactPitchMin, impactPitchMax);
    }

    void SpawnVisual()
    {
        if (arrowVisualPrefab == null)
            return;

        if (spawnedVisual != null)
            Destroy(spawnedVisual);

        spawnedVisual = Instantiate(arrowVisualPrefab, transform);
        spawnedVisual.transform.localPosition = Vector3.zero;
        spawnedVisual.transform.localRotation = Quaternion.Euler(visualLocalEuler);
        spawnedVisual.transform.localScale = Vector3.one * Mathf.Max(0.1f, visualScale);

        foreach (Collider col in spawnedVisual.GetComponentsInChildren<Collider>(true))
            col.enabled = false;

        EnsureProjectileEmission();
    }

    void EnsureProjectileEmission()
    {
        if (spawnedVisual == null || !boostVisualEmission)
            return;

        Renderer[] renderers = spawnedVisual.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
                continue;

            Material mat = renderer.material;
            if (mat == null)
                continue;

            if (mat.HasProperty("_EmissionColor"))
            {
                Color emission = mat.GetColor("_EmissionColor");
                // マテリアルに弱い Emission しか無い場合でも弾として見える強さにする
                float brightness = emission.r * 0.3f + emission.g * 0.6f + emission.b * 0.1f;
                if (brightness < 1.5f)
                {
                    Color baseColor = mat.HasProperty("_BaseColor")
                        ? mat.GetColor("_BaseColor")
                        : new Color(0.55f, 1f, 0.35f, 1f);
                    mat.SetColor("_EmissionColor", baseColor * 4.5f);
                }

                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
        }
    }

    void FixedUpdate()
    {
        if (SceneTravelCombatSuspend.IsActive)
            return;

        if (hitConsumed)
            return;

        // 渦の中で止めている間は動かさない（PlayerAbsorbResolver が飲む時間）。
        if (Time.unscaledTime < _absorbHoldUntilUnscaled)
            return;

        // 一斉射で同時に何発も口に入ると、渦は 1 フレームに 1 発ずつ飲む。0.1 秒の止めでは飲み切れず、
        // 残った弾が渦を抜けて目の前の床で爆ぜていた（吸った直後に「食らった」絵になる）。
        // 渦が開いている間は、口の中で待たせ続ける（最大 extendAbsorbHoldSeconds）。
        if (_absorbHoldDone && _absorbHoldExtended < extendAbsorbHoldSeconds
            && PlayerAbsorbState.HasAbsorbBox
            && (PlayerAbsorbState.IsAbsorbWindowActive() || DrainNetOut())
            && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole
            && SphereTouchesAbsorbBox(HitCenter, 0.6f))
        {
            // 同じ一斉射の弾が今まさに飲まれたなら、一緒に飲む（渦は 1 発ずつしか判定しないので、
            // 待たせるだけだと 2 発目まで 0.6 秒空き、3 発目は飲まれずに口を抜けていた）。
            if (swallowAlongsideSeconds > 0f && Time.unscaledTime - s_lastVortexSwallowUnscaled <= swallowAlongsideSeconds)
            {
                DespawnForAbsorb();
                return;
            }
            _absorbHoldExtended += AbsorbHoldSeconds;
            _absorbHoldUntilUnscaled = Time.unscaledTime + AbsorbHoldSeconds;
            return;
        }

        if (Time.time >= expireAt)
        {
            if (_explodeOnExpire && !_envDestroyed)
            {
                PlayImpactSfx(wallImpactClips, HitCenter);
                if (HasAreaOfEffect)
                    ApplyAreaDamage(HitCenter);
                SpawnImpactBurst();
                _envDestroyed = true;
            }
            Destroy(gameObject);
            return;
        }

        // 山なりのときだけ速度を積分する。arcGravity が 0 の弾（矢・火の弾）は
        // velocity が一度も書き換わらないので、従来と1ミリも変わらない等速直線のまま。
        if (arcGravity > 0f && !IsPulled)
            velocity += arcGravity * Time.fixedDeltaTime * Vector3.down;

        Vector3 step;
        if (IsPulled)
        {
            Vector3 current = body != null ? body.position : transform.position;
            float sp = Mathf.Max(velocity.magnitude, _pullSpeed);
            Vector3 to = _pullPoint - current;
            step = to.sqrMagnitude > 1e-6f ? to.normalized * Mathf.Min(to.magnitude, sp * Time.fixedDeltaTime) : Vector3.zero;
            if (step.sqrMagnitude > 1e-8f) velocity = step.normalized * sp;
        }
        else if (_path.IsActive)
        {
            // 曲線経路（氷槍の弧）。位置は body.position を基準に進める ―― 下で MovePosition に足すのと同じ値。
            Vector3 current = body != null ? body.position : transform.position;
            step = _path.Advance(current, Time.fixedDeltaTime, out Vector3 heading);
            velocity = heading * velocity.magnitude;
        }
        else
        {
            step = velocity * Time.fixedDeltaTime;
        }

        traveled += step.magnitude;

        // 魔法壁に当たるなら、壁を削ってここで消える（跳ね返さない）。
        if (TryReflectOffMagicWall(step))
            return;

        // 予兆どおりに落ちる弾（ウィザードの火球・氷槍）も、開いた口のそばを通るなら口で止める（2026-11-15 本人「全然吸えない」）。
        // 下の進路なぞり（甘く見る）は直線の速い弾だけだったので、落ちてくる弾は小さな口の箱をぴったり通らないと飲めなかった。
        // 最小版の最初の口は手のひら大（約 0.36m）なので、狙われた本人の前で口を開けていても、弾は口の脇を抜けて足元で爆ぜていた。
        if (_landsAtPoint && TryStopNearOpenMouth(step, LandingAbsorbForgiveRadius))
            return;

        // 見た目の大きさで体に触れていたら、そこで当たる（火球の炎が体を包んでいるのに素通りしない）。
        if (TryBodyContact())
            return;

        // 予兆どおりの着弾: このステップで穂先が着弾点に届くなら、そこで落とす。
        if (_landsAtPoint)
        {
            Vector3 dir = velocity.sqrMagnitude > 1e-6f ? velocity.normalized : transform.forward;
            if (Vector3.Dot(_landingPoint - HitCenter, dir) <= step.magnitude)
            {
                LandAtPoint(_landingPoint);
                return;
            }
        }

        // 判定を穂先へずらした弾は、出た瞬間に<b>柄の途中にいる相手</b>を拾えない
        // （穂先はもう相手の向こう側）。発射直後に一度だけ柄全体を見る。
        if (!_shaftChecked && colliderForwardOffset > 0.01f && traveled >= minTravelBeforeHit)
        {
            _shaftChecked = true;
            CheckShaftOverlapOnce();
        }

        // 1 ステップで大きく進む弾（超高速弾）だけ、進路をなぞって当たりと渦の判定を取る。
        if (!_landsAtPoint && step.sqrMagnitude > SweepStepThreshold * SweepStepThreshold && SweepAlongStep(step))
            return;

        if (body != null)
        {
            // <b>Rigidbody を動かす回と、transform を直接書く回を混ぜてはいけない。</b>
            //
            // ここで transform.rotation に代入すると、PhysX は「外から姿勢を差し替えられた」
            // と解釈して剛体を transform の値へ同期し直す ―― その結果、同じ物理ステップに
            // 積んだ MovePosition が<b>毎フレーム打ち消される</b>。
            // 速度も traveled も進み続けるのに位置だけ動かない、という形で出る
            // （実測: 767m ぶん進んだことになっているのに、弾は発射位置から1mmも動いていなかった）。
            //
            // 直線の弾がこれまで無事だったのは、回転を一度も書き換えないから。
            // 向きを毎フレーム更新する弾（山なり・曲線経路）だけ MoveRotation を使う。
            if (AlignsRotationToVelocity && velocity.sqrMagnitude > 1e-6f)
                body.MoveRotation(BuildTravelRotation(velocity));

            body.MovePosition(body.position + step);
        }
        else
        {
            if (AlignsRotationToVelocity && velocity.sqrMagnitude > 1e-6f)
                transform.rotation = BuildTravelRotation(velocity);

            transform.position += step;
        }
    }

    /// <summary>
    /// 魔法壁に当たるなら、壁を 1 削ってここで消える（2026-10-14 自分「反射は強すぎる。ただの壁に。耐久 8」）。
    /// 敵の弾は魔法も矢も同じく 1。敵は壁越しにプレイヤーを見つけて撃つので、放っておくと壁は削られていく盾になる。
    /// 壁の当たり（コライダー）にも普通の壁として止まるが、削るのはこちらで確実に 1 回だけ行う。
    /// </summary>
    bool TryReflectOffMagicWall(Vector3 step)
    {
        float radius = hitCollider != null ? hitCollider.radius * Mathf.Abs(transform.lossyScale.x) : 0.25f;
        if (!MagicWall.TryFindHit(transform.position, step, radius, out MagicWall wall, out Vector3 point, out Vector3 normal, out _))
            return false;

        wall.ApplyOreHit(MagicWall.EnemyAttackChip, point, dealerRoot);
        transform.position = point + normal * 0.05f;
        PlayImpactSfx(wallImpactClips, point);
        SpawnImpactBurst();
        UpdateThreatRegistry(false);
        DestroyLandingMarker();
        _envDestroyed = true;
        Destroy(gameObject);
        return true;
    }

    /// <summary>落ちてくる弾（予兆どおりに着弾）が、口の箱から何m離れて通っても口で止めるか。</summary>
    const float LandingAbsorbForgiveRadius = 1.2f;

    /// <summary>
    /// このステップの進路が開いた口（ドレインホールの箱）の近くを通るなら、口の中で止めて飲ませる。止めたら true。
    /// 飲まれなければ（魔力でない等）、止めた時間ぶん遅れてそのまま落ちる。
    /// </summary>
    bool TryStopNearOpenMouth(Vector3 step, float forgive)
    {
        if (_absorbHoldDone || hitConsumed || hitCollider == null || !PlayerAbsorbState.HasAbsorbBox)
            return false;
        if (PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole)
            return false;
        if (!(PlayerAbsorbState.IsAbsorbWindowActive() || (extendAbsorbHoldSeconds > 0f && DrainNetOut())))
            return false;

        float distance = step.magnitude;
        Vector3 dir = distance > 1e-4f ? step / distance : Vector3.zero;
        float radius = hitCollider.radius * Mathf.Abs(transform.lossyScale.x);
        Vector3 start = body != null ? body.position : transform.position;
        Vector3 centerOffset = HitCenter - transform.position;
        for (float d = 0f; ; d += AbsorbSampleSpacing)
        {
            float at = Mathf.Min(d, distance);
            if (SphereTouchesAbsorbBox(start + centerOffset + dir * at, radius + forgive))
            {
                Vector3 hold = start + dir * at;
                if (!SphereTouchesAbsorbBox(hold + centerOffset, radius))
                    hold = PlayerAbsorbState.AbsorbBoxBounds.center - centerOffset;
                if (body != null) body.position = hold;
                transform.position = hold;
                Physics.SyncTransforms();
                _absorbHoldDone = true;
                _absorbHoldUntilUnscaled = Time.unscaledTime + AbsorbHoldSeconds;
                return true;
            }
            if (at >= distance)
                break;
        }
        return false;
    }

    /// <summary>この長さ（m/ステップ）を超えて進む弾だけ、進路をなぞって当たりを取る。</summary>
    const float SweepStepThreshold = 0.75f;
    static readonly RaycastHit[] s_sweepHits = new RaycastHit[32];
    /// <summary>環境に当たって Destroy を予約した。Destroy は遅延なので、同じフレームの二重処理を止めるために持つ。</summary>
    bool _envDestroyed;

    /// <summary>
    /// このステップで進む線分を判定球でなぞり、近い順に通常の着弾処理（<see cref="OnTriggerEnter"/>）へ通す。
    /// 当たって弾が終わったら true（呼び出し側は移動しない）。当たらなければ位置を戻して false。
    ///
    /// 着弾処理は弾が<b>当たった位置</b>で行わせる（着弾の閃光や壁の音が、手前や奥で出ないように）。
    /// </summary>
    bool SweepAlongStep(Vector3 step)
    {
        if (hitCollider == null)
            return false;

        float distance = step.magnitude;
        if (distance < 1e-4f)
            return false;

        Vector3 dir = step / distance;
        float radius = hitCollider.radius * Mathf.Abs(transform.lossyScale.x);
        Vector3 from = HitCenter;

        // 吸収の判定 Box（ドレインホールの渦）に入るなら、そこまでで止める。
        // 1 ステップが 6m もあると、渦（奥行き 2m 前後）を丸ごと飛び越して、
        // 渦の側（PlayerAbsorbResolver は毎フレーム位置を見るだけ）が一度も弾を捕まえられない。
        float limit = distance;
        bool stopInAbsorbBox = false;
        if (!_absorbHoldDone && PlayerAbsorbState.HasAbsorbBox && (PlayerAbsorbState.IsAbsorbWindowActive() || (extendAbsorbHoldSeconds > 0f && DrainNetOut())))
        {
            for (float d = 0f; ; d += AbsorbSampleSpacing)
            {
                float at = Mathf.Min(d, distance);
                // 甘く見る: 渦の箱は小さい(約2m×1.8m)ので、狙いが少しずれた弾は箱のすぐ脇を抜けて本体に当たる。
                // 箱の近く(AbsorbForgiveRadius以内)を通る弾は、渦に入ったものとして止める。
                if (SphereTouchesAbsorbBox(from + dir * at, radius + AbsorbForgiveRadius))
                {
                    limit = at;
                    stopInAbsorbBox = true;
                    break;
                }

                if (at >= distance)
                    break;
            }
        }

        Vector3 start = transform.position;
        Vector3 centerOffset = from - start;
        int count = limit > 1e-3f
            ? Physics.SphereCastNonAlloc(from, radius, dir, s_sweepHits, limit,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)
            : 0;

        // 近い順（挿入ソート。数は少ない）。
        for (int i = 1; i < count; i++)
        {
            RaycastHit key = s_sweepHits[i];
            int j = i - 1;
            while (j >= 0 && s_sweepHits[j].distance > key.distance)
            {
                s_sweepHits[j + 1] = s_sweepHits[j];
                j--;
            }
            s_sweepHits[j + 1] = key;
        }

        for (int i = 0; i < count; i++)
        {
            Collider col = s_sweepHits[i].collider;
            if (col == null || col == hitCollider || col.transform.IsChildOf(transform))
                continue;

            // 面にちょうど接した位置だと、床かどうかの判定（ComputePenetration）が貫通を見つけられない。
            // 少しだけめり込ませて渡す。
            transform.position = start + dir * (s_sweepHits[i].distance + SweepContactNudge);
            OnTriggerEnter(col);
            if (this == null || hitConsumed || _envDestroyed)
                return true;
        }

        if (stopInAbsorbBox)
        {
            // 渦の中で一瞬止める。この間に PlayerAbsorbResolver が飲めば DespawnForAbsorb で消える。
            // 飲まれなければ（魔力でない・窓が閉じた）、止めた時間ぶんだけ遅れてそのまま飛ぶ。
            Vector3 holdPoint = start + dir * limit;
            // 箱に触れていない(甘く見て止めた)ときは箱の中心へ寄せる。
            // PlayerAbsorbResolver は弾の判定が本当に箱に届いたかを見るため、寄せないと飲めない。
            if (!SphereTouchesAbsorbBox(holdPoint + centerOffset, radius))
                holdPoint = PlayerAbsorbState.AbsorbBoxBounds.center - centerOffset;
            transform.position = holdPoint;
            Physics.SyncTransforms();
            _absorbHoldDone = true;
            _absorbHoldUntilUnscaled = Time.unscaledTime + AbsorbHoldSeconds;
            return true;
        }

        transform.position = start;
        return false;
    }

    /// <summary>ON: 直線の弾も床で止まる（既定は床をすり抜ける）。床に当たる光線用。</summary>
    bool _stopOnFloor;
    public void ConfigureStopOnFloor(bool value) => _stopOnFloor = value;

    /// <summary>
    /// 射程の端まで飛んだら、その場で着弾として爆ぜる（10/16）。
    /// 火の弾は外れると床をすり抜けて地中を飛び、寿命で黙って消えていた ―― 「爆発しない」の正体。
    /// </summary>
    bool _explodeOnExpire;
    public void ConfigureExplodeOnExpire(bool value) => _explodeOnExpire = value;

    const float SweepContactNudge = 0.05f;
    const float AbsorbSampleSpacing = 0.25f;
    /// <summary>高速弾が渦の箱から何m離れて通っても「渦に入った」とみなすか。</summary>
    const float AbsorbForgiveRadius = 0.9f;
    /// <summary>渦に入った弾を止めておく実時間（秒）。判定は LateUpdate なので、最低でも数フレーム見せる。</summary>
    const float AbsorbHoldSeconds = 0.1f;

    [Tooltip("渦の口で待たせる長さの上限（実時間）。0 で前のまま（0.1 秒だけ止めて、飲まれなければ飛んでいく）。")]
    [SerializeField, Range(0f, 1.5f)] float extendAbsorbHoldSeconds = 0.6f;
    float _absorbHoldExtended;
    [Tooltip("口の中で待っている弾は、別の弾が飲まれてからこの秒数以内なら一緒に飲まれる（奪うのは 1 回だけ）。0 で一緒に飲まない。")]
    [SerializeField, Range(0f, 2f)] float swallowAlongsideSeconds = 1.0f;
    static float s_lastVortexSwallowUnscaled = -999f;

    /// <summary>渦の口で弾が粘って（抵抗して）いる最中の強さ 0〜1（実時間）。腕の引っ張り・渦のうねりが読む。</summary>
    public static float VortexStruggle01
    {
        get
        {
            float e = Time.unscaledTime - s_lastVortexSwallowUnscaled;
            if (e < 0f || e > VortexSwallowTotalSeconds) return 0f;
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(VortexSwallowTotalSeconds * 0.6f, VortexSwallowTotalSeconds, e));
        }
    }

    /// <summary>直近で弾を飲みきった時刻（実時間）。飲み込みの反動に使う。</summary>
    public static float LastVortexGulpUnscaled => s_lastVortexSwallowUnscaled + VortexSwallowTotalSeconds;
    static PlayerDrainHoleSkill s_drainForHold;

    [Tooltip("渦が出ている間、口からこの距離以内で地形に当たった弾は爆ぜずに渦へ飲まれる。0 で前のまま。")]
    [SerializeField, Range(0f, 5f)] float swallowNearVortexRadius = 2.5f;

    bool TrySwallowNearVortex()
    {
        if (swallowNearVortexRadius <= 0f || hitConsumed) return false;
        if (!PlayerAbsorbState.HasAbsorbBox || PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole) return false;
        if (!DrainNetOut()) return false;
        if (Vector3.Distance(HitCenter, PlayerAbsorbState.AbsorbBoxBounds.center) > swallowNearVortexRadius) return false;
        DespawnForAbsorb();
        return true;
    }
    /// <summary>渦がまだ出ているか（判定の窓は 1 発飲むと開き直しまで閉じるので、窓だけ見ると口の中の弾を手放してしまう）。</summary>
    static bool DrainNetOut()
    {
        if (s_drainForHold == null) s_drainForHold = FindFirstObjectByType<PlayerDrainHoleSkill>();
        return s_drainForHold != null && s_drainForHold.IsNetActive;
    }
    bool _absorbHoldDone;
    float _absorbHoldUntilUnscaled;

    static bool SphereTouchesAbsorbBox(Vector3 center, float radius)
    {
        var sphereBounds = new Bounds(center, Vector3.one * (radius * 2f));
        if (!PlayerAbsorbState.AbsorbBoxBounds.Intersects(sphereBounds))
            return false;

        if (!PlayerAbsorbState.HasOrientedCastBox)
            return true;

        return PlayerAbsorbGeometry.OrientedBoxIntersectsBounds(
            PlayerAbsorbState.AbsorbBoxBounds.center,
            PlayerAbsorbState.OrientedCastBoxRotation,
            PlayerAbsorbState.OrientedCastBoxSize,
            sphereBounds);
    }

    /// <summary>
    /// 根元から判定球までの柄をなぞり、既に重なっている相手へ通常の着弾処理を通す。
    /// 壁・地形は見ない（柄が壁を跨いでいても、弾が消えるのは穂先が当たったとき）。
    /// </summary>
    void CheckShaftOverlapOnce()
    {
        if (hitCollider == null || hitConsumed)
            return;

        float radius = hitCollider.radius * Mathf.Abs(transform.lossyScale.x);
        Collider[] hits = Physics.OverlapCapsule(
            transform.position,
            HitCenter,
            radius,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < hits.Length && !hitConsumed && this != null; i++)
        {
            Collider other = hits[i];
            if (other == null || other == hitCollider)
                continue;
            if (CombatLineOfSightUtility.IsEnvironmentOccluder(other))
                continue;
            OnTriggerEnter(other);
        }
    }


    /// <summary>
    /// 進行方向を向く回転。
    ///
    /// 真上・真下へ飛んでいるとき <see cref="Quaternion.LookRotation"/> に
    /// <see cref="Vector3.up"/> を渡すと、前方と上が平行になって基準が潰れる。
    /// 山なりの弾は打ち上げの頂点付近で必ずそこを通るので、上ベクトルを選び直す。
    /// </summary>
    static Quaternion BuildTravelRotation(Vector3 direction)
    {
        Vector3 forward = direction.normalized;
        Vector3 up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.99f
            ? Vector3.forward
            : Vector3.up;
        return Quaternion.LookRotation(forward, up);
    }

    void OnTriggerEnter(Collider other)
    {
        if (hitConsumed || _envDestroyed || other == null)
            return;

        // プレイヤーに付いた「判定用のトリガー」（吸収の危険範囲 2.2m の箱・パリィの受け 1.5m の箱）は体ではない（2026-11-15）。
        // 体の 1m 以上手前でこれに触れて爆ぜ、範囲ダメージで本人に当たっていた ―― 開いた口の前で火球が勝手に割れて「全然吸えない」。
        // 体の当たりは CharacterController（トリガーでない）が受ける。
        if (other.isTrigger && IsPlayerSensorTrigger(other))
            return;

        if (dealerRoot != null && other.transform.IsChildOf(dealerRoot))
            return;

        // 壁など環境に当たったら消す（床は無視）
        if (CombatLineOfSightUtility.IsEnvironmentOccluder(other))
        {
            // 渦の口のすぐそばで潰れる弾は、爆ぜさせずに渦へ飲ませる（2026-10-19 夜）。
            // 一斉射の 3 発目が口の手前の床・壁に触れて、吸った直後に目の前で爆発していた。
            if (TrySwallowNearVortex())
                return;

            // <b>山なりの弾は、出た瞬間の重なりで死なせない。</b>
            //
            // 直線の弾は床を無条件ですり抜けるので、発射位置が地形と重なっていても
            // 生き残っていた。山なりの弾は「床に落ちるのが終わり方」なので床でも消す
            // ようにしたが、そうすると<b>発射した最初のフレームで足元の地形に触れて
            // 即座に消える</b>ようになる ―― 撃ったのに何も飛んでこない、の正体がこれ。
            //
            // 敵の体から離れるまでのぶんだけ、環境との接触を見送る。
            // 直線の弾には掛けない（壁に密着して撃ったとき素通りされると困る）。
            if (arcGravity > 0f && traveled < minTravelBeforeHit)
                return;

            // 直線の弾が床をすり抜けるのは、まっすぐ飛ぶ物が地形の凹凸を舐めただけで
            // 消えないようにするため。山なりの弾は落ちて終わるので、そこは分ける。
            if (IsFloorContact(other) && arcGravity <= 0f && !_stopOnFloor)
                return;

            if (logDespawnReason)
            {
                Debug.Log($"[{nameof(EnemyRangedProjectile)}] 環境に当たって消えた: "
                    + $"'{other.name}'（床={IsFloorContact(other)} 飛距離={traveled:0.00}m "
                    + $"位置={transform.position}）", this);
            }

            if (_landsAtPoint)
            {
                // 着弾点の手前で壁に刺さった。輪の中なら輪の判定を出す（輪の外で刺さったなら判定なし ―― 輪の外は安全）。
                Vector3 hc = HitCenter;
                Vector3 flat = hc - _landingAreaCenter; flat.y = 0f;
                if (flat.sqrMagnitude <= areaRadius * areaRadius)
                {
                    LandAtPoint(hc);
                    return;
                }
                PlayImpactSfx(wallImpactClips, hc);
                SpawnImpactBurst();
                DestroyLandingMarker();
                _envDestroyed = true;
                Destroy(gameObject);
                return;
            }

            PlayImpactSfx(wallImpactClips, HitCenter);

            // 地面や壁で潰れたときこそ範囲攻撃の本番。
            // 直撃していなくても、着弾点の近くにいれば浴びる。
            ApplyAreaDamage(HitCenter);

            SpawnImpactBurst();
            _envDestroyed = true;
            Destroy(gameObject);
            return;
        }

        // 予兆どおりに落ちる弾でも、飛んでいる途中でプレイヤーの体に触れたらそこで当たる（2026-10-17）。
        // 以前は「輪の外で当たると予兆が嘘になる」として途中の体を素通りさせていたが、
        // 本人「着弾地点以外で Player に当たらない」―― 目の前を通る火球・氷槍が素通りする方が嘘に見える。
        if (_landsAtPoint)
        {
            if (traveled < minTravelBeforeHit || !PassesTargetTag(other))
                return;
            Health bodyHealth = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();
            if (bodyHealth == null || bodyHealth.IsDead)
                return;

            Vector3 contact = HitCenter;
            if (HasAreaOfEffect)
            {
                PlayImpactSfx(hitImpactClips, contact);
                ApplyAreaDamage(contact, directContact: true);
                SpawnImpactBurst();
            }
            else
            {
                TryHitCollider(other);
                if (!hitConsumed)
                    return;
            }

            try { _onLanded?.Invoke(contact, contact); }
            catch (System.Exception e) { Debug.LogException(e, this); }
            _onLanded = null;
            DestroyLandingMarker();
            if (!hitConsumed)
                ConsumeHit();
            return;
        }

        // 発射直後は発射元付近の誤ヒットを避ける
        if (traveled < minTravelBeforeHit)
            return;

        // 範囲攻撃を持つ弾は、体に触れた時点で<b>その場で潰れる</b>。
        // 単体ダメージと範囲ダメージの両方を通すと1発で二重に入る。
        if (HasAreaOfEffect && PassesTargetTag(other))
        {
            PlayImpactSfx(hitImpactClips, HitCenter);
            // 体に触れた上での呼び出しなので直撃扱い。
            // ここを普通の範囲ダメージとして払うと、太い弾ほど
            // 「当たったのに入らない」が増える。
            ApplyAreaDamage(HitCenter, directContact: true);
            SpawnImpactBurst();
            ConsumeHit();
            return;
        }

        TryHitCollider(other);
    }

    /// <summary>
    /// 床との接触か。押し出し方向が上向きなら床とみなす。
    /// </summary>
    bool IsFloorContact(Collider other)
    {
        if (hitCollider == null || other == null)
            return false;

        if (!Physics.ComputePenetration(
                hitCollider,
                transform.position,
                transform.rotation,
                other,
                other.transform.position,
                other.transform.rotation,
                out Vector3 separationDirection,
                out _))
        {
            // 貫通計算できない場合は最近点で下方向接触かを見る
            // 凸でないメッシュは最近点を出せない（エラーになり、結果は今までも「床でない」だった）
            if (other is MeshCollider mesh && !mesh.convex)
                return false;
            Vector3 closest = other.ClosestPoint(HitCenter);
            Vector3 toHit = closest - HitCenter;
            return toHit.y < -0.05f && Mathf.Abs(toHit.y) >= Mathf.Abs(toHit.x) && Mathf.Abs(toHit.y) >= Mathf.Abs(toHit.z);
        }

        // 床から上へ押し出されている = 床に乗っている
        return separationDirection.y > 0.55f;
    }

    void TryHitCollider(Collider other)
    {
        if (hitConsumed || other == null)
            return;

        if (dealerRoot != null && other.transform.IsChildOf(dealerRoot))
            return;

        if (!PassesTargetTag(other))
            return;

        Health health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();
        if (health == null || health.IsDead)
            return;

        // 壁越し（プレイヤーが壁に張り付いている等）は当たらない
        if (!HasClearShotTo(health.transform))
            return;

        if (!ShouldAcceptHit(health, out _))
            return;

        Vector3 hitPoint = DamageHitContext.ResolveHitPoint(other, transform);
        var hitContext = DamageHitContext.AtPoint(
            hitPoint,
            -1,
            dealerRoot).WithPenetration(penetration);
        float beforeHp = health.CurrentHealth;
        health.TakeDamage(damage, in hitContext);

        // 弾は近接ヒットボックスを通らないので、被弾の手応え（ヒットストップ・カメラ）を
        // ここで自分から報せる。要求値ではなく実際に減った HP を渡す。
        if (health.CompareTag("Player"))
        {
            float dealt = Mathf.Max(0f, beforeHp - health.CurrentHealth);
            Vector3 from = dealerRoot != null ? dealerRoot.position : transform.position;
            PlayerHitImpact.Report(health.transform.position, from, dealt);

            // 状態異常は死亡判定のあとに乗せる。倒れた相手に毒を入れても
            // HUD にアイコンだけ残って、何も刻まないまま次の周回へ持ち越される。
            if (applyAilmentOnHit && !health.IsDead)
            {
                if (ailmentKind == PlayerStatusAilmentKind.Burn) FireBurn.Apply(health, dealerRoot);
                else PlayerStatusAilments.Apply(ailmentKind, health.gameObject, ailmentLevel);
            }

            if (frostChillOnHit > 0 && !health.IsDead)
                FrostStatus.ApplyChill(health.gameObject, frostChillOnHit);
        }

        PlayImpactSfx(hitImpactClips, hitPoint);
        SpawnImpactBurst();
        TryApplyKnockback(other.transform);
        ConsumeHit();
    }

    /// <summary>撃った側の装備貫通力を引く。ステータスが無ければ 0（＝従来どおり防御がそのまま効く）。</summary>
    float ResolveDealerPenetration()
    {
        if (dealerRoot == null)
            return 0f;

        IUnitCombatStats stats = dealerRoot.GetComponentInChildren<IUnitCombatStats>(true)
            ?? dealerRoot.GetComponentInParent<IUnitCombatStats>();
        return stats != null ? Mathf.Max(0f, stats.Penetration) : 0f;
    }

    bool HasClearShotTo(Transform target)
    {
        if (target == null)
            return false;

        Vector3 eye = transform.position;
        Vector3 aim = target.position + Vector3.up * 1.0f;
        return CombatLineOfSightUtility.HasClearLineOfSight(
            eye,
            aim,
            dealerRoot,
            target,
            Physics.DefaultRaycastLayers);
    }

    static bool IsPlayerSensorTrigger(Collider other)
    {
        for (Transform walk = other.transform; walk != null; walk = walk.parent)
            if (walk.CompareTag("Player"))
                return true;
        return false;
    }

    bool PassesTargetTag(Collider other)
    {
        if (other.CompareTag("Player"))
            return true;

        if (other.CompareTag(CompanionCombatBody.CompanionTag))
            return true;

        Rigidbody rb = other.attachedRigidbody;
        if (rb != null)
        {
            if (rb.CompareTag("Player") || rb.CompareTag(CompanionCombatBody.CompanionTag))
                return true;
        }

        Transform walk = other.transform;
        while (walk != null)
        {
            if (walk.CompareTag("Player") || walk.CompareTag(CompanionCombatBody.CompanionTag))
                return true;
            walk = walk.parent;
        }

        return false;
    }

    bool ShouldAcceptHit(Health health, out PlayerDamageReceiveResult result)
    {
        var ctx = new PlayerDamageHitContext
        {
            Channel = PlayerDamageChannel.Projectile,
            Target = health,
            DealerRoot = dealerRoot,
            Source = this,
            ThreatCollider = hitCollider,
            DamageAmount = damage,
            ApplyKnockback = applyKnockbackOnHit,
            // 弾が到達する頃には敵の ActiveAttackId は硬直明けで消えている。
            // 近接攻撃と同じく、ここで攻撃 ID を明示する。
            StealAttackId = stealAttackId,
        };
        return PlayerDamageReceiveGate.ShouldAcceptDamage(in ctx, out result);
    }

    void TryApplyKnockback(Transform hitTransform)
    {
        if (!applyKnockbackOnHit || hitTransform == null || dealerRoot == null)
            return;

        PlayerKnockbackController knockback = hitTransform.GetComponentOrNull<PlayerKnockbackController>()
            ?? hitTransform.GetComponentInParent<PlayerKnockbackController>();
        if (knockback == null)
            return;

        Vector3 away = hitTransform.position - dealerRoot.position;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-6f)
            away = -dealerRoot.forward;
        away.Normalize();

        if (knockback.TryBeginKnockback(
                away,
                Mathf.Max(0f, knockbackHorizontalLaunchSpeed),
                Mathf.Max(0f, knockbackVerticalLaunchSpeed)))
            return;
    }

    /// <summary>
    /// 吸収された1発だけを消す（多段技を全部消さないための入口）。
    /// 当たった扱いにはせず、脅威登録と判定だけ落としてから
    /// プレイヤーへ吸い込まれるように消える。
    ///
    /// 「奪った」は本来プレイヤー側の UI でしか分からない。
    /// 飛んできた弾が自分の方へ吸われて消えることで、
    /// 画面の中だけで「奪って打ち消した」が完結する。
    /// </summary>
    public void DespawnForAbsorb()
    {
        if (hitConsumed)
            return;

        // 当たり判定と脅威登録は先に落とす。吸い込みの間に当たられては困る。
        hitConsumed = true;
        RaiseResolved(HitCenter, true);
        // 飲まれた槍は落ちてこない。地面に残した予兆も消す。
        _onLanded = null;
        DestroyLandingMarker();
        UpdateThreatRegistry(false);
        if (hitCollider != null)
            hitCollider.enabled = false;

        if (flightLoopSource != null)
            flightLoopSource.Stop();

        // ── 渦に飲まれたときは、渦の口へ ──
        //
        // 以前は渦で受けても<b>プレイヤーの体へ</b>吸い寄せていた。渦は体の 3m 前にあるので、
        // 弾は渦を素通りして持ち主の方へ這っていき、「渦が飲んだ」ではなく
        // 「渦を抜けて自分に当たりに来た」に見えていた。
        // しかもスケール時間で動かしていたので、ヒットストップ（0.02）と吸収スロー（0.18）の中で
        // 0.3 秒の吸い込みが実時間で 1.5 秒以上に引き伸ばされ、弾がのろのろ漂っていた。
        //
        // 渦のときは口へ、実時間で一気に、渦の軸まわりに巻き込みながら潰す。
        PlayerDrainHoleSkill vortex = ResolveVortex();
        if (vortex != null && isActiveAndEnabled)
        {
            s_lastVortexSwallowUnscaled = Time.unscaledTime;
            if (PlayerSkillAbsorbSteal.LastDodgeStoleSkill && vortexGoldParticles)
                StolenSkillAbsorbVfx.Play(transform, ResolveAbsorbTarget());

            StartCoroutine(CoAbsorbIntoVortex(vortex));
            return;
        }

        Transform player = ResolveAbsorbTarget();
        if (!absorbIntoPlayerOnSuccess || player == null || !isActiveAndEnabled)
        {
            Destroy(gameObject, 0.05f);
            return;
        }

        // 金色の粒は「奪えた」ときだけ。打ち消しただけのときは吸い込む動きのみで、
        // 何も得ていないのに報酬の絵が出ないようにする。
        if (PlayerSkillAbsorbSteal.LastDodgeStoleSkill)
            StolenSkillAbsorbVfx.Play(transform, player);

        StartCoroutine(CoAbsorbIntoPlayer(player));
    }

    [Header("渦に飲まれたとき")]
    [Tooltip("渦（ドレインホール）に飲まれたとき、口へ吸い込まれて消えるまでの秒数（実時間）。\n\n"
        + "<b>短く。</b>長いと『弾が漂っている』に見える。飲み込みは一瞬で、その後の余韻は渦側の演出が受け持つ。")]
    [SerializeField, Range(0.05f, 0.5f)] float vortexAbsorbSeconds = 0.16f;

    [Tooltip("吸い込まれる間に渦の軸まわりを何度回るか。0 でまっすぐ。")]
    [SerializeField, Range(0f, 720f)] float vortexAbsorbSwirlDegrees = 260f;

    [Tooltip("掴まれた瞬間に一度ふくらむ倍率。ふくらんでから潰れると『握りつぶされた』に見える。")]
    [SerializeField, Range(1f, 2f)] float vortexAbsorbGrabSwell = 1.35f;

    [Tooltip("口の前で粘る（抵抗する）秒数（実時間・2026-10-19 夜）。震えて膨らんだり縮んだりしながら少しずつ口へ寄り、そのあと一気に巻き込まれる。0 で前のまま。\n"
        + "PlayerDrainHoleSkill の gulpDelaySeconds は、これと vortexAbsorbSeconds の合計に合わせる。")]
    [SerializeField, Range(0f, 0.6f)] float vortexStruggleSeconds = 0.22f;
    [SerializeField, Range(0f, 0.5f)] float vortexStruggleShake = 0.12f;
    [Tooltip("粘っている間の脈打ちの強さ（2026-10-19）。前は 0.22 固定。大きいと炎が画面を覆って何が吸われているか読めない。")]
    [SerializeField, Range(0f, 0.4f)] float vortexStrugglePulse = 0.06f;
    [Tooltip("掴まれたら、弾の周りのぼんやりした光（材質名に glow）を消し、点光源を弱める。")]
    [SerializeField] bool vortexHideGlowOnGrab = true;
    [Tooltip("粘っている間・掴まれた瞬間の大きさの上限（元の何倍まで）。2 で前のまま。1 前後にすると膨らまずに、口の方向へ細長く引き伸ばされる。")]
    [SerializeField, Range(0.2f, 2f)] float vortexStruggleMaxScale = 0.45f; // 2026-10-21 0.8→0.45: 大火球が白い球になって口を隠していた
    [Tooltip("口の方向へ引き伸ばす強さ（0 で前のまま）。弾の向きを口へ向けて、その軸だけ伸ばす。")]
    [SerializeField, Range(0f, 2f)] float vortexStruggleStretch = 1.4f;
    [Tooltip("渦に掴まれた瞬間、ワールドに残る炎の尾・煙・火の粉（Simulation Space = World の粒と Trail）を止める（2026-10-19）。"
        + "OFF で前のまま。前は渦の中で回されるたびに尾が画面いっぱいに描かれ、炎が画面を覆っていた。")]
    [SerializeField] bool vortexStopWorldTrails = true;
    [Tooltip("渦に飲まれて技を奪えたとき、金色の粒（StolenSkillAbsorbVfx）を出す。2026-10-19: 安っぽい粒を外す試し。")]
    [SerializeField] bool vortexGoldParticles = false;
    [Tooltip("止めた尾が消えるまでの秒数（残っている粒の寿命をこれに縮める）。")]
    [SerializeField, Range(0.02f, 0.6f)] float vortexWorldTrailFade = 0.12f;

    void StopWorldTrailsForVortex()
    {
        foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps.main.simulationSpace != ParticleSystemSimulationSpace.World)
                continue;
            ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            int n = ps.particleCount;
            if (n <= 0) continue;
            var buf = new ParticleSystem.Particle[n];
            n = ps.GetParticles(buf);
            for (int i = 0; i < n; i++)
                if (buf[i].remainingLifetime > vortexWorldTrailFade)
                {
                    buf[i].startLifetime = Mathf.Max(0.01f, buf[i].startLifetime * vortexWorldTrailFade / buf[i].remainingLifetime);
                    buf[i].remainingLifetime = vortexWorldTrailFade;
                }
            ps.SetParticles(buf, n);
        }
        foreach (var tr in GetComponentsInChildren<TrailRenderer>(true))
        {
            tr.emitting = false;
            tr.time = Mathf.Min(tr.time, vortexWorldTrailFade);
        }
    }

    public static float VortexSwallowTotalSeconds = 0.38f;

    /// <summary>今この弾を飲んだ渦。ドレインホールの判定で成立したときだけ返す。</summary>
    static PlayerDrainHoleSkill ResolveVortex()
    {
        if (PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole)
            return null;

        return FindFirstObjectByType<PlayerDrainHoleSkill>();
    }

    /// <summary>
    /// 渦の口へ巻き込みながら潰す。口は回収の間に手元へ戻っていくので、行き先は毎フレーム引き直す。
    ///
    /// 動きの順番:
    ///   0〜20%  掴まれて一度ふくらむ（握られた）
    ///   20〜100% 軸まわりに巻きながら口へ加速、大きさは 0 へ（飲まれた）
    /// 位置は加速（u²）、回転も同じ u² ―― 口に近いほど速く回るのが渦の絵。
    /// </summary>
    IEnumerator CoAbsorbIntoVortex(PlayerDrainHoleSkill vortex)
    {
        Vector3 startScale = transform.localScale;
        VortexSwallowTotalSeconds = vortexStruggleSeconds + vortexAbsorbSeconds;

        // 止めの瞬間に、弾の今の形のまま細かい粒に変わり、すぐ口の奥へ吸い込まれる（2026-10-28 本人）。
        // 弾の絵はその場で消す。弾そのもの（判定の後片付け）は前と同じ尺だけ残してから消す。
        if (AbsorbDissolveFx.ShatterOnAbsorb && vortex != null && vortex.AbsorbDissolveOn)
        {
            Vector3[] pts = AbsorbShapeSampler.FromRenderers(gameObject, AbsorbDissolveFx.ShatterPointCount);
            Color col = ResolveDissolveColor();
            if (vortexStopWorldTrails)
                StopWorldTrailsForVortex();
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
                if (r != null) r.enabled = false;
            foreach (ParticleSystem ps in GetComponentsInChildren<ParticleSystem>())
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (Light l in GetComponentsInChildren<Light>())
                if (l != null) l.enabled = false;
            if (pts.Length > 0)
                vortex.PlayAbsorbDissolveFromPoints(pts, col, AbsorbDissolveFx.ShatterHoldSeconds, AbsorbDissolveFx.ShatterStaggerSeconds);
            float waitT = 0f;
            float total = Mathf.Max(0.1f, VortexSwallowTotalSeconds);
            while (waitT < total)
            {
                waitT += GameplayWorldPause.DeltaTime;
                yield return null;
            }
            Destroy(gameObject);
            yield break;
        }
        if (vortexStopWorldTrails)
            StopWorldTrailsForVortex();
        // 掴まれたら、弾の周りのぼんやりした大きな光（glow）と点光源を消す（2026-10-21）。
        // 大火球は光が直径 4m 近くあり、口と吸い込みが白い球に隠れていた。芯の炎は残す
        if (vortexHideGlowOnGrab)
        {
            foreach (ParticleSystemRenderer pr in GetComponentsInChildren<ParticleSystemRenderer>())
                if (pr != null && pr.sharedMaterial != null && pr.sharedMaterial.name.ToLowerInvariant().Contains("glow"))
                    pr.enabled = false;
            foreach (Light l in GetComponentsInChildren<Light>())
                if (l != null) l.intensity *= 0.3f;
        }

        // ── 抵抗（粘る）──
        // 口の前で震えながら膨らんだり縮んだりし、少しずつ口へ引き寄せられる。世界は止まっているので実時間で動かす。
        if (vortexStruggleSeconds > 0.001f)
        {
            Vector3 s0 = transform.position - vortex.VisualMouthCenter;
            float st = 0f;
            while (st < vortexStruggleSeconds && vortex != null)
            {
                st += GameplayWorldPause.DeltaTime;
                float k = Mathf.Clamp01(st / vortexStruggleSeconds);
                Vector3 creep = Vector3.Lerp(s0, s0 * 0.7f, k * k);
                Vector3 jitter = new Vector3(
                    Mathf.PerlinNoise(st * 60f, 0.1f) - 0.5f,
                    Mathf.PerlinNoise(0.3f, st * 60f) - 0.5f,
                    Mathf.PerlinNoise(st * 55f, 0.7f) - 0.5f) * (2f * vortexStruggleShake * (0.5f + k));
                transform.position = vortex.VisualMouthCenter + creep + jitter;
                float pulse = 1f + vortexStrugglePulse * Mathf.Sin(st * Mathf.PI * 2f * Mathf.Lerp(9f, 22f, k)) * (0.6f + 0.4f * k);
                float uni = Mathf.Min(vortexStruggleMaxScale, Mathf.Lerp(1f, vortexAbsorbGrabSwell, k) * pulse);
                if (vortexStruggleStretch > 0.001f)
                {
                    Vector3 toMouth = vortex.VisualMouthCenter - transform.position;
                    if (toMouth.sqrMagnitude < 1e-4f) toMouth = -(vortex.VisualRotation * Vector3.forward);
                    transform.rotation = Quaternion.LookRotation(toMouth.normalized);
                    float len = 1f + vortexStruggleStretch * k;
                    float thin = 1f / Mathf.Sqrt(len);
                    transform.localScale = Vector3.Scale(startScale, new Vector3(thin, thin, len)) * uni;
                }
                else
                    transform.localScale = startScale * uni;
                yield return null;
            }
            startScale = transform.localScale;
        }

        // 抵抗が終わった＝崩れ始め。元の色の粒にほどけて渦の奥へ流れ込む（2026-10-21）。弾そのものは下で縮んで消える
        if (vortex != null && vortex.AbsorbDissolveOn)
        {
            float vr = ResolveDissolveRadius(out Vector3 vc);
            vortex.PlayAbsorbDissolve(vc, vr, ResolveDissolveColor(), 0f, Mathf.Max(0.08f, vortexAbsorbSeconds));
        }

        Vector3 startOffset = transform.position - vortex.VisualMouthCenter;
        float duration = Mathf.Max(0.05f, vortexAbsorbSeconds);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (vortex == null)
                break;

            // 実時間。飲んだ瞬間はヒットストップ中なので、スケール時間だと止まったままになる。
            elapsed += GameplayWorldPause.DeltaTime;
            float u = Mathf.Clamp01(elapsed / duration);
            float pulled = u * u;

            Vector3 mouth = vortex.VisualMouthCenter;
            Vector3 axis = vortex.VisualRotation * Vector3.forward;

            Vector3 offset = Vector3.Lerp(startOffset, Vector3.zero, pulled);
            offset = Quaternion.AngleAxis(vortexAbsorbSwirlDegrees * pulled, axis) * offset;
            transform.position = mouth + offset;

            float swell = u < 0.2f
                ? Mathf.Lerp(1f, vortexAbsorbGrabSwell, Mathf.Sin(u / 0.2f * Mathf.PI * 0.5f))
                : Mathf.Lerp(vortexAbsorbGrabSwell, 0f, Mathf.SmoothStep(0f, 1f, (u - 0.2f) / 0.8f));
            transform.localScale = startScale * Mathf.Min(vortexStruggleMaxScale, swell);

            yield return null;
        }

        Destroy(gameObject);
    }

    /// <summary>見た目の大きさ（粒を出す半径）。描画物の外形から。</summary>
    float ResolveDissolveRadius(out Vector3 center)
    {
        center = transform.position;
        Renderer[] rs = GetComponentsInChildren<Renderer>();
        bool has = false; Bounds b = default;
        foreach (Renderer r in rs)
        {
            if (r == null || !r.enabled || r is TrailRenderer || r is LineRenderer) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        if (!has) return 0.3f;
        return Mathf.Clamp(Mathf.Min(b.extents.x, Mathf.Min(b.extents.y, b.extents.z)) * 1.2f + 0.05f, 0.15f, 1.2f);
    }

    /// <summary>弾の色（粒の色）。粒の発生源の開始色のうち、いちばん鮮やかなもの。無ければ材質の色。</summary>
    Color ResolveDissolveColor()
    {
        Color best = new Color(1f, 0.55f, 0.2f, 1f);
        float bestScore = -1f;
        foreach (ParticleSystem ps in GetComponentsInChildren<ParticleSystem>(true))
        {
            var sc = ps.main.startColor;
            Color c = sc.mode == ParticleSystemGradientMode.Color ? sc.color
                : sc.mode == ParticleSystemGradientMode.TwoColors ? Color.Lerp(sc.colorMin, sc.colorMax, 0.5f)
                : sc.gradient != null ? sc.gradient.Evaluate(0.3f) : sc.color;
            Color.RGBToHSV(c, out _, out float s, out float v);
            float score = s * Mathf.Min(1f, v);
            if (score > bestScore) { bestScore = score; best = c; }
        }
        if (bestScore < 0.15f)
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                Material m = r != null ? r.sharedMaterial : null;
                if (m == null) continue;
                if (m.HasProperty("_BaseColor")) { best = m.GetColor("_BaseColor"); break; }
                if (m.HasProperty("_Color")) { best = m.GetColor("_Color"); break; }
            }
        }
        float mx = Mathf.Max(0.001f, best.maxColorComponent);
        best = new Color(best.r / mx, best.g / mx, best.b / mx, 1f); // 明るさをそろえる（暗い色でも光る）
        return best;
    }

    /// <summary>吸い込み先のプレイヤー。吸収判定に使っている本体を優先する。</summary>
    static Transform ResolveAbsorbTarget()
    {
        PlayerAbsorbZone zone = PlayerAbsorbZone.PlayerZone;
        if (zone != null)
            return zone.transform;

        GameObject go = GameObject.FindGameObjectWithTag("Player");
        return go != null ? go.transform : null;
    }

    IEnumerator CoAbsorbIntoPlayer(Transform player)
    {
        Vector3 startPos = transform.position;
        Vector3 startScale = transform.localScale;
        float duration = Mathf.Max(0.05f, absorbSeconds);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (player == null)
                break;

            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / duration);

            // 位置は加速（吸い込まれる）、大きさは最初から線形に縮める。
            // 位置も大きさも加速にすると、前半その場で固まって「止まった弾」に見える。
            float pulled = u * u;

            transform.position = Vector3.Lerp(
                startPos, StolenSkillAbsorbVfx.ResolveAbsorbPoint(player), pulled);
            transform.localScale = startScale * Mathf.Lerp(1f, Mathf.Clamp01(absorbEndScale), u);
            yield return null;
        }

        Destroy(gameObject);
    }

    /// <summary>刀の魔断で当たりを見る点（弾の頭）。</summary>
    public Vector3 BladeCutProbePosition => HitCenter;

    /// <summary>今の速度（m/s）。刀の魔断の先読みに使う。</summary>
    public Vector3 BladeCutVelocity => velocity;

    /// <summary>
    /// 刀（妖刀の居合い・飛ぶ斬撃）で斬り落とされた。ダメージも爆発も出さずに消える。
    /// 演出（火花・音）は斬った側が出す。吐き出したスティールは起きない（吸ったとは扱わない）。
    /// </summary>
    public void CutByBlade(Vector3 cutPoint)
    {
        if (hitConsumed)
            return;

        hitConsumed = true;
        RaiseResolved(cutPoint, false);
        _onLanded = null;
        DestroyLandingMarker();
        UpdateThreatRegistry(false);
        if (hitCollider != null)
            hitCollider.enabled = false;
        if (flightLoopSource != null)
            flightLoopSource.Stop();
        Destroy(gameObject);
    }

    void ConsumeHit()
    {
        hitConsumed = true;
        UpdateThreatRegistry(false);
        if (hitCollider != null)
            hitCollider.enabled = false;

        // 破棄まで 0.05 秒あるので、飛翔音がここで止まらないと着弾音に被って濁る。
        if (flightLoopSource != null)
            flightLoopSource.Stop();

        Destroy(gameObject, 0.05f);
    }

    void UpdateThreatRegistry(bool active)
    {
        if (active)
        {
            if (!s_activeThreats.Contains(this))
                s_activeThreats.Add(this);
        }
        else
        {
            s_activeThreats.Remove(this);

            // 脅威でなくなった＝飲む対象でもなくなった。
            // ここは無効化・破棄・着弾・渦に飲まれた、の4経路が全部通る唯一の場所なので、
            // 旗の取り下げをここ1箇所に置けば消し忘れが起きない。
            ReleaseAbsorbableTell();
        }
    }
}
