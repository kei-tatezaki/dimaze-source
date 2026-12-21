using UnityEngine;

/// <summary>
/// プレイヤーが杖を装備している間だけ生えている呪文モジュール。
///
/// 設計の要点:
///   - 敵の <see cref="WizardAttackBase"/> とは完全に別系統。あちらは「敵 AI がターゲットを
///     指定してコルーチンで撃つ」形で、カーソル照準の通常攻撃とは噛み合わないため共有しない。
///   - 呪文は杖アイテムに属する（<see cref="ItemData.staffPlayerSpellPrefab"/>）。
///     杖を持ち替えれば呪文も変わり、外せば消える。
///   - スキル枠（PlayerSkillRegistry の4枠）には一切乗らない。攻撃ボタンで出る通常攻撃であり、
///     ストック・クールダウン・習得の概念を持たない。
///   - 入力・攻撃クールダウン・スタミナ・回避ロックは <see cref="SimpleSwordAttack"/> 側で
///     完結しているので、ここでは「いつ・どこから・何を撃つか」だけを持つ。
///
/// ── 仕様は呪文ごとに、このプレハブが持つ ──────────────────────
/// 照準（銃口の決め方）も溜めも予兆も、<b>撃ち手ではなく呪文が持つ</b>。
/// 撃ち手が一括で持つと、杖を持ち替えても弾の出方が同じになってしまい、
/// 「どの杖か」がダメージ数値の違いだけになる。
/// ここに置いてあるぶんは全部、杖ごとに別の値を入れてよい。
///
/// もう1つ、型として大事な理由がある。<b>予兆と実弾が同じ式を通ることの保証</b>だ。
/// 照準設定を撃ち手が持ち、解いた向きだけを呪文へ渡す形にすると、
/// 呪文が独自に基点をずらした瞬間に「予兆の輪」と「実際に飛ぶ線」が静かにズレる。
/// 呪文自身が照準を解き、呪文自身が予兆を答えるなら、ズレようがない。
/// </summary>
public abstract class PlayerStaffSpell : MonoBehaviour, IPlayerSkillAimPreviewSource
{
    [Header("魔法陣")]
    [Tooltip("発動位置に出す魔法陣（色・向き・層・閃光はこの設定）。空なら出さない。")]
    [SerializeField] MagicCircleStyle magicCircle;

    /// <summary>この呪文の魔法陣の設定。空なら出さない。</summary>
    public MagicCircleStyle MagicCircle => magicCircle;

    [Tooltip("ON: 撃つと自動で浅い右肩越しの構えになる（SpellCastStanceCamera）。溜め中・連射中は構えたまま、撃たなくなって 0.8 秒で戻る。")]
    [SerializeField] bool castStanceCamera;

    /// <summary>撃つと構えカメラに入るか。</summary>
    public bool CastStanceCamera => castStanceCamera;

    [Header("狙い")]
    [Tooltip("銃口の決め方と狙点の解き方。予兆と実弾はここを共有する。\n\n"
        + "muzzleMode = Auto なら杖装備中は自動で『体の正面・穂先の高さ』になる。")]
    [SerializeField] PlayerProjectileAimSettings aim = new()
    {
        muzzleMode = PlayerSkillMuzzleMode.Auto,
        aimMaxDistance = 120f,
        minAimDistance = 2.5f,
        maxPitchDegrees = 80f,
    };

    [Header("溜めと予兆")]
    [Tooltip("ON: 押してから溜めて放つ。溜め球と着弾サークルが出る。\n\n"
        + "<b>杖の通常攻撃はここで性格が決まる。</b>剣は振れば当たるが、杖は"
        + "「撃つと決めてから弾が出るまで」の窓を晒して撃つ ―― その窓の長さが chargeSeconds。\n\n"
        + "<b>recastIntervalSeconds は杖では使わない。</b>"
        + "次に撃てるまでの間隔は SimpleSwordAttack の攻撃クールダウンが持っている。")]
    [SerializeField] PlayerSkillChargedCast chargedCast = new()
    {
        enabled = true,
        chargeSeconds = 0.85f,
        showTelegraph = true,
    };

    [Header("スタミナ溜め（押し続けて伸ばす）")]
    [Tooltip("ON: 基本詠唱が終わっても攻撃ボタンを押し続けている限り、スタミナを払って溜め続けられる。\n\n"
        + "<b>時間ではなくスタミナで買う。</b>溜めの上限を秒数だけで決めると、"
        + "『毎回いちばん長く溜めるのが最適』になって選択が消える。"
        + "スタミナを代価にすると、直前に回避したか・走ったかで溜められる量が変わり、"
        + "『いま溜めるか、残しておくか』が毎回の判断になる。")]
    [SerializeField] bool overchargeEnabled = false;

    [Tooltip("基本詠唱の先、追加で溜められる最大秒数。ここに達したら自動で放つ。")]
    [SerializeField, Min(0.05f)] float overchargeMaxSeconds = 1.5f;

    [Tooltip("溜めている間の毎秒スタミナ消費。0 まで削り切ったら<b>強制発動</b>する。\n\n"
        + "途中で溜めが止まって固まるのではなく撃たせるのは、"
        + "『スタミナが尽きた』を<b>弾が出る</b>という分かる形で返すため ――"
        + " 何も起きずに止まると、入力を取りこぼしたのか息切れなのか区別がつかない。")]
    [SerializeField, Min(0f)] float overchargeStaminaPerSecond = 45f;
    [Tooltip("ON: 溜めに上限を置かない。手を離すか、スタミナが尽きるまで育ち続ける。\n\n"
        + "<b>overchargeMaxSeconds は『上限』ではなく『1 周分の長さ』になる。</b>"
        + " 溜め量（overcharge01）はこの秒数で割った値のまま伸びるので、1 を超えることがある。\n\n"
        + "上限を置かないと、溜めを止めるのはスタミナだけになる ―― 『いつ放すか』が"
        + "時計ではなく残量との相談に変わる。")]
    [SerializeField] bool overchargeUncapped = false;


    [Header("発射タイミング（溜めが OFF のときだけ）")]
    [Tooltip("唱えモーション（ItemData.attackClip1）のどこで撃つか。0.5 なら半分再生した時点。")]
    [SerializeField, Range(0f, 1f)] float releaseNormalizedTime = 0.5f;

    [Tooltip("唱えモーションが未設定のときに使う固定ディレイ（秒）。")]
    [SerializeField, Min(0f)] float fallbackReleaseDelaySeconds = 0.25f;

    [Header("威力")]
    [Tooltip("与ダメージ = UnitStats.Attack × この値 ÷ 100。\n\n"
        + "プレイヤーの Attack は<b>武器ごとに固定</b>（杖の固定攻撃力 × レア度の小さな倍率）。"
        + "氷槍は 100 にして、杖の攻撃力がそのまま槍 1 本のダメージになるようにする。")]
    [SerializeField, Min(0f)] float damagePercent = 100f;

    [Tooltip("この値を下回らない。Attack が極端に低いときの保険。")]
    [SerializeField, Min(0.05f)] float minDamage = 1f;

    /// <summary>溜めて放つ呪文か。OFF なら唱えモーションの途中でそのまま出る。</summary>
    public bool UsesChargedCast => chargedCast != null && chargedCast.enabled;

    /// <summary>溜め・予兆の設定。撃ち手が溜め表示を作るのに使う。</summary>
    public PlayerSkillChargedCast ChargedCast => chargedCast;

    /// <summary>押し続けて溜めを伸ばせる呪文か。</summary>
    public bool UsesOvercharge => overchargeEnabled && overchargeMaxSeconds > 0.01f;

    /// <summary>
    /// 1発撃つのに要るスタミナ（溜めぶんは含まない）。0 なら武器種の既定コストのまま。
    ///
    /// <b>呪文が値段を持てるようにしてある理由。</b>
    /// 武器の攻撃コストは「振る／撃つ」という動作の値段で、杖なら一律に安い。
    /// だが氷槍のように<b>1発の単位そのものが決まっている</b>呪文では、
    /// 単押しだけ別料金になると「1本＝20スタミナ」という約束が最初の1本だけ破れる。
    /// そこを呪文側で言い切れるようにした。
    ///
    /// 撃ち手はこの値と武器の既定コストの<b>差額</b>だけを追加で取るので、
    /// 二重取りにはならない（合計はちょうどこの値になる）。
    /// </summary>
    public virtual float CastStaminaCost => 0f;

    /// <summary>
    /// 追加で溜められる最大秒数。
    ///
    /// <b>virtual なのは、溜めの単位が呪文で違うから。</b>火は「秒」で連続的に育つので
    /// ここの値がそのまま上限になるが、氷は「1本ぶん」という離散の単位を持っていて、
    /// 上限は本数から逆算される。秒数を直接持たせると、本数を変えるたびに
    /// 秒数を計算し直して入れ直すことになり、必ずどちらかが古いまま残る。
    /// </summary>
    public virtual float OverchargeMaxSeconds => Mathf.Max(0.05f, overchargeMaxSeconds);

    /// <summary>溜め中の毎秒スタミナ消費。</summary>
    public virtual float OverchargeStaminaPerSecond => Mathf.Max(0f, overchargeStaminaPerSecond);
    /// <summary>
    /// 溜めに上限が無いか。true なら自動発射をしないし、溜め量も 1 で頭打ちにならない。
    ///
    /// <b>上限を消すと、代価を払う場所がスタミナだけになる。</b>
    /// 秒数の上限があるうちは「溜め切るのが常に最適」でも問題なかったが、
    /// 無くなると「どこで止めるか」が残量との取引になる ―― 溜めたぶんだけ、
    /// 回避も走りも次の1発も削られる。
    /// </summary>
    public virtual bool OverchargeUncapped => overchargeUncapped;


    /// <summary>
    /// 撃ち手が「いまの照準文脈」を作る口。連射（ガトリング）のように
    /// <b>発射が1瞬で終わらない</b>呪文が、弾ごとに狙いを解き直すために要る。
    ///
    /// 撃った瞬間の解を撃ち手から1つ貰うだけの形にすると、連射中はカーソルを動かしても
    /// 全弾が同じ点へ飛ぶ ―― 「薙ぎ払う」ができなくなる。
    /// 呪文が文脈を貰って自分で解けば、既存の「予兆と実弾は同じ式」の保証も崩れない。
    /// </summary>
    public System.Func<PlayerAimPreviewContext> AimContextProvider { get; set; }

    /// <summary>
    /// 発射がまだ続いているか。連射中の呪文はここが true のあいだ
    /// 撃ち手が唱えモーションを畳まない（撃ち終わる前に腕が下りるのを防ぐ）。
    /// </summary>
    public virtual bool IsFiring => false;

    /// <summary>
    /// 唱え開始から発射までの秒数。
    /// 溜めが ON ならその溜め時間そのもの ―― <b>溜め球が満ちる瞬間に弾が出る</b>。
    /// ここをアニメ側の都合で別に決めると、輪が満ちてから弾が出るまでの空白が生まれ、
    /// 「予兆どおりに来なかった」に見える。
    /// </summary>
    public float ResolveReleaseDelaySeconds(AnimationClip castClip)
    {
        if (UsesChargedCast)
            return chargedCast.ResolveChargeSeconds();

        return castClip != null
            ? Mathf.Max(0f, castClip.length * releaseNormalizedTime)
            : Mathf.Max(0f, fallbackReleaseDelaySeconds);
    }

    /// <summary>
    /// 唱えモーションの再生速度。<b>振りかぶりが終わる瞬間に弾が出る</b>ように伸縮させる。
    ///
    /// 溜め時間はクリップの長さと無関係に決まるので、等速で流すと必ずどちらかが余る。
    /// 早く終われば「腕は下ろしたのに弾はまだ」、遅ければ「弾が出たのにまだ振りかぶっている」。
    /// どちらも<b>溜めて放った</b>という手応えを壊す ―― 見ている絵と、来る弾が別々の話になる。
    /// クリップ内の発射点（releaseNormalizedTime）が溜め終わりに重なるよう速度で合わせる。
    /// </summary>
    public float ResolveCastAnimationSpeed(AnimationClip castClip, float releaseDelaySeconds)
    {
        if (castClip == null || releaseDelaySeconds <= 1e-3f)
            return 1f;

        float clipSecondsUntilRelease = castClip.length * Mathf.Max(0.01f, releaseNormalizedTime);
        if (clipSecondsUntilRelease <= 1e-3f)
            return 1f;

        // 極端な溜め時間で紙芝居／早送りにならないよう頭打ちにする。
        // 合わせきれないときは絵の側が破綻するより、少しズレるほうがまし。
        return Mathf.Clamp(clipSecondsUntilRelease / releaseDelaySeconds, 0.25f, 3f);
    }

    /// <summary>装備込み Attack から与ダメージを算出する。</summary>
    public float ResolveDamage(UnitStats stats) =>
        stats == null
            ? minDamage
            : Mathf.Max(minDamage, stats.Attack * (damagePercent / 100f));

    /// <summary>
    /// 銃口・狙点・向きを解く。<b>溜め中の毎フレームと、発射の瞬間の両方がここを通る。</b>
    /// 通るのが同じ関数なので、溜め中に動いても予兆は必ず実弾と一致する。
    /// </summary>
    public bool TrySolveAim(in PlayerAimPreviewContext context, out PlayerProjectileAimSolution solution) =>
        PlayerProjectileAim.TrySolve(
            context.aimCamera,
            context.casterTransform,
            context.launchAnchor,
            aim,
            context.ResolveFallbackDirection(),
            out solution);

    /// <summary>
    /// 溜め中に出す予兆。<b>実弾と同じ値から作ること。</b>
    /// 予兆用に別の計算を書くと、弾速や寿命を変えた日に予兆だけ古い答えを返し続ける ――
    /// そして嘘の予兆は、予兆が無いより悪い（プレイヤーはそれを信じて撃つので）。
    /// </summary>
    public abstract bool TryBuildAimPreview(
        in PlayerAimPreviewContext context,
        out PlayerSkillAimPreview preview);

    /// <summary>
    /// 実際に撃つ。呼ばれるのは発射タイミングに達した瞬間なので、照準はもう確定している。
    ///
    /// <b>銃口と向きを1つの解（<see cref="PlayerProjectileAimSolution"/>）で受け取る理由。</b>
    /// 以前は「向き」だけを渡し、弾を出す位置は呪文側が独自のオフセットで決めていた。
    /// 向きは<b>足元</b>から狙点への線なのに、弾はそこから 1.15m 上で生まれる ――
    /// 出発点と計算の起点が別の点なので、弾は必ず狙点の 1.15m 上を通っていた。
    /// 銃口を先に決め、その銃口から狙点への向きを取り、<b>同じ銃口から</b>弾を出す。
    /// この3つを揃いで渡す限り、視差は原理的に起きない。
    /// </summary>
    /// <param name="caster">撃った本人（弾の所有者・自傷防止に使う）。</param>
    /// <param name="solution">銃口・狙点・向きの揃い。銃口以外の場所から弾を出してはいけない。</param>
    /// <param name="damage">解決済みの与ダメージ。</param>
    /// <param name="penetration">装備由来の貫通力。</param>
    /// <param name="overcharge01">
    /// 追加で溜めた量（0=基本詠唱のみ, 1=上限まで溜めた）。
    /// <b>これで何が変わるかは呪文が決める。</b>火は弾が育ち、氷は本数が増える ――
    /// 撃ち手が「大きくする」と決め打つと、杖を持ち替えても溜めの意味が同じになってしまう。
    /// </param>
    public abstract void Cast(
        Transform caster,
        in PlayerProjectileAimSolution solution,
        float damage,
        float penetration,
        float overcharge01);
}
