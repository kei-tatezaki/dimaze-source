using System.Collections;
using UnityEngine;

/// <summary>
/// 溜めたぶん<b>本数が増える</b>杖呪文。アイススピア用。
///
/// <b>なぜ肥大化させないのか。</b>
/// 火（<see cref="PlayerStaffProjectileSpell"/>）は溜めて1発を育てる。同じ見返りを氷にも付けると、
/// 杖を持ち替えても「溜めると強い弾が出る」で、色が違うだけの武器になる。
/// 氷は<b>数</b>で払い戻す ―― 溜めた時間だけ槍がストックされ、放つと連射になる。
///
/// この差はそのまま使い方の差になる:
///   火 … 溜めきった1発を当てるか外すかの博打。外したら丸損。
///   氷 … 撃ちながらカーソルを振れる。1体に集中させても、複数へ薙いでもよい。
///        代わりに撃ち終わるまでの約 0.4 秒、身動きが取れない。
///
/// <b>弾ごとに狙いを解き直す。</b>撃った瞬間の解を1つ使い回すと、連射中にカーソルを
/// 動かしても全弾が同じ点へ飛ぶ ―― 「薙ぎ払う」が成立しなくなる。
/// 解き直しには撃ち手が渡す <see cref="PlayerStaffSpell.AimContextProvider"/> を通すので、
/// 予兆と同じ式のまま毎弾やり直せる。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerStaffVolleySpell : PlayerStaffProjectileSpell
{
    [Header("連射（溜めきったときの見返り）")]
    [Tooltip("溜め上限で撃つ本数。溜めなしなら常に1本。")]
    [SerializeField, Range(1, 16)] int maxVolleyCount = 7;

    [Tooltip("溜めを使わない（overchargeEnabled = OFF）ときに 1 回で撃つ本数。\n"
        + "2026-10-12: 杖は『スタミナがある限り溜める』をやめ、ウィザードと同じく押したら決まった本数を撃つ。")]
    [SerializeField, Range(1, 16)] int fixedVolleyCount = 3;

    [Tooltip("弾と弾の間隔（秒）。短いほどガトリングらしくなるが、"
        + "短すぎると1発の塊に見えて『連射している』が読めなくなる。")]
    [SerializeField, Min(0.01f)] float volleyIntervalSeconds = 0.07f;

    [Tooltip("槍1本ぶんのスタミナ。<b>溜めの上限を決めているのはこれ。</b>\n\n"
        + "秒数ではなくスタミナで本数が決まるので、"
        + "『いま何本まで出せるか』はスタミナゲージを見れば分かる ――"
        + " 溜めながら残量を数えなくてよい。")]
    [SerializeField, Min(1f)] float staminaPerProjectile = 20f;

    [Tooltip("槍1本が形になるまでの秒数。\n\n"
        + "<b>これが「溜めている感触」そのもの。</b>短いと本数だけがカウンタのように増え、"
        + "1本ずつ組み上がっている実感が消える。0.5〜0.7 あたりが目安。")]
    [SerializeField, Min(0.05f)] float secondsPerProjectile = 0.6f;

    [Tooltip("連射時の1発あたり与ダメージ倍率。\n\n"
        + "<b>1.0 = 減らさない。</b>本数が増えても1本の重さは変わらない ――"
        + " 代価はスタミナで既に払っているので、そのうえダメージまで割ると二重取りになる。")]
    [SerializeField, Range(0.05f, 1f)] float volleyDamagePerShot = 1f;

    [Tooltip("連射のばらつき（度）。0 で完全に同一線上。\n\n"
        + "少しだけ散らすと『ばら撒いている』が伝わるが、大きくすると予兆が嘘になる。"
        + " 散らしたぶんは着弾サークルを広げて必ず告知すること。")]
    [SerializeField, Range(0f, 6f)] float volleySpreadDegrees = 1.8f;

    [Tooltip("連射の着弾サークル倍率（溜め上限のとき）。ばらつきの範囲を告知する役。")]
    [SerializeField, Min(1f)] float volleyMarkerMultiplier = 2.1f;

    [Tooltip("2発目以降も発射音を鳴らすか。OFF なら初弾だけ（音が潰れるのを避ける）。")]
    [SerializeField] bool playSfxPerShot = true;

    /// <summary>
    /// 組みかけの槍が撃たれるときの、最小の見た目倍率。
    ///
    /// ダメージは形成度にそのまま比例させるが、大きさまで 0 まで絞ると
    /// 「何か透明な物が飛んだ」になって当たっても理由が分からない。
    /// 弱いことは<b>細さ</b>で伝わればよく、消える必要はない。
    ///
    /// <b>この式は形成 VFX と共有する定数。</b>手元に浮かんでいる組みかけの槍と、
    /// 実際に飛ぶ槍の太さが違うと、予告としての意味が消える。
    /// </summary>
    public const float PartialMinScale = 0.35f;

    [Header("弧を描く軌道")]
    [Tooltip("ON: 槍が直線ではなく、1本ごとにランダムな弧を描いて飛ぶ。\n\n"
        + "<b>弧は必ず狙点で元の照準線へ戻る。</b>横へ膨らむのは撃ち出しから狙点までの間だけで、"
        + "狙点とその先は予兆の線と同じ。着弾サークルの告知は嘘にならない。")]
    [SerializeField] bool arcFlight = true;

    [Tooltip("弧の膨らみの大きさ。<b>狙点までの距離に対する比</b>で、1本ごとにこの範囲から選ぶ。\n\n"
        + "比で持つのは、遠くへ撃つときだけ弧が目立ち、近くでは控えめになるように ―― "
        + "距離によらず同じ幅で膨らむと、至近で槍が横へ逸れて見える。")]
    [SerializeField] Vector2 arcBulgeRatioRange = new Vector2(0.04f, 0.10f);

    [Tooltip("弧の膨らみの上限（m）。遠距離で槍が大きく振れすぎるのを抑える。")]
    [SerializeField, Min(0f)] float arcMaxBulgeMeters = 1.6f;

    [Tooltip("膨らむ向きの縦成分。0 なら真横（左右）だけ、1 なら横と同じ幅だけ上下にも振れる。\n\n"
        + "見下ろし視点では縦の振れは見えにくいが、入れると連射が平面に並ばず立体的に散る。")]
    [SerializeField, Range(0f, 1f)] float arcVerticalRatio = 0.35f;

    [Tooltip("狙点がこれより近いと弧を描かず直進する（m）。至近は直線のほうが確実に当たる。")]
    [SerializeField, Min(0f)] float arcMinDistanceMeters = 3f;

    [Header("氷の効果（アイスウィザードの氷槍と同じ）")]
    [Tooltip("当たった敵に付ける冷えの段数（FrostStatus。2 段で凍結）。0 なら付けない。\n\n"
        + "ウィザードの氷槍・スキル版と同じ 1。<b>1 本では冷えだけで、2 本目で凍る</b> ――"
        + " 連射するほど凍りやすいのは、本数で払っている溜めの見返りとして筋が通る。")]
    [SerializeField, Min(0)] int frostChillOnHit = 1;

    [Tooltip("ON: 最初に当たった敵・壁・床で砕けて、着弾の範囲の中の敵を全部巻き込む（冷えも全員に）。\n"
        + "OFF: 貫通する点当たり（直撃した敵だけ）。\n\n"
        + "範囲の半径は着弾サークルの基準半径（impactMarkerRadius）。輪 = 判定。")]
    [SerializeField] bool explodeOnImpact = true;

    [Tooltip("直撃しなかった相手へのダメージ倍率。1 で輪の中は全部同じ威力（スキル版・ウィザードと同じ）。")]
    [SerializeField, Range(0.05f, 1f)] float impactAreaDamageRatio = 1f;

    [Tooltip("着弾で地面から生やす氷の材質（空なら氷は生やさない）。ウィザードの氷槍と同じ M_FrostShell。")]
    [SerializeField] Material impactIceMaterial;
    [Tooltip("氷の広さ（着弾の範囲の半径に対する倍率）。")]
    [SerializeField, Range(0.3f, 1.5f)] float impactIceRadiusScale = 0.85f;
    [SerializeField, Range(3, 24)] int impactIceSpikeCount = 11;
    [SerializeField, Min(0.1f)] float impactIceHoldSeconds = 0.6f;
    [SerializeField] AudioClip[] impactIceRiseClips;
    [SerializeField, Range(0f, 1f)] float impactIceRiseVolume = 0.7f;
    [SerializeField] AudioClip[] impactIceShatterClips;
    [SerializeField, Range(0f, 1f)] float impactIceShatterVolume = 0.4f;

    // 同じ場所へ続けて当たった氷は、IceSpikeBurst が新しく作らず育てる（連射するほど氷が大きくなる）。
    // 以前はここで「近い・同じ瞬間なら生やさない」と間引いていたが、育てるほうが絵になり、数も増えない。

    [Header("大槍（融合）の効果")]
    [Tooltip("大槍が当たった敵に付ける冷えの段数。FrostStatus の chillToFreeze（既定 2）以上なら<b>当たった全員が一撃で凍る</b>。\n\n"
        + "細槍は 1 本では冷えだけで、2 本目で凍る。大槍は『凍らせて止める』技なので、範囲に入った全員を即座に凍らせる。")]
    [SerializeField, Min(0)] int fusedFrostChillOnHit = 2;

    [Tooltip("大槍が凍らせたときの凍結時間の倍率。1 で細槍と同じ。\n\n"
        + "FrostStatus 側の凍結秒数（敵 2.0 など）に掛かる。")]
    [SerializeField, Range(1f, 4f)] float fusedFreezeSecondsScale = 1.75f;

    [Tooltip("大槍の着弾の範囲の半径倍率（細槍の範囲 = impactMarkerRadius に対する倍率）。\n\n"
        + "範囲は凍結と範囲ダメージの両方の広さ。予兆の輪は、大槍を含むときこの範囲を包む大きさに広げる。")]
    [SerializeField, Range(1f, 4f)] float fusedImpactAreaScale = 2f;

    [Tooltip("大槍の範囲ダメージ倍率（直撃以外）。範囲が広いので、細槍（impactAreaDamageRatio）より下げてある。")]
    [SerializeField, Range(0.05f, 1f)] float fusedImpactAreaDamageRatio = 0.5f;

    [Tooltip("大槍の着弾で生やす氷柱の本数。範囲が広いぶん、細槍より多くする。")]
    [SerializeField, Range(3, 24)] int fusedImpactIceSpikeCount = 18;

    [Tooltip("ON: 大槍の着弾で、範囲の縁に霜の輪を出す（輪の半径 = 範囲の半径）。『ここまで凍る』が着弾の瞬間に読める。")]
    [SerializeField] bool fusedShowRangeRing = true;

    [Tooltip("大槍が着弾した瞬間に世界を止める長さ（実時間・秒）。0 で止めない。\n\n"
        + "5 本ぶんが 1 点に入った重さを、画面で返す。既に誰かが時間を遅くしているとき（吸収のスローなど）は譲って止めない。")]
    [SerializeField, Range(0f, 0.15f)] float fusedImpactHitStopSeconds = 0.045f;

    [Tooltip("大槍の着弾でカメラを揺らす強さ。0 で揺らさない。")]
    [SerializeField, Range(0f, 0.5f)] float fusedImpactShakeAmplitude = 0.10f;

    [SerializeField, Range(0.05f, 1f)] float fusedImpactShakeSeconds = 0.28f;

    /// <summary>
    /// いま撃とうとしている 1 発が大槍か。<see cref="ConfigureProjectileBeforeLaunch"/> が読む。
    /// 撃つ直前の設定は基底が弾ごとに呼ぶ口で、引数に「大槍か」を足せないので、撃つ側が先に立てておく。
    /// </summary>
    bool _currentShotFused;

    Coroutine _volley;
    int _shotsRemaining;

    /// <summary>まだ撃っていない<b>完成した</b>槍の本数（初弾を除く）。</summary>
    int _fullShotsRemaining;
    /// <summary>
    /// まだ撃っていない<b>大槍</b>の本数（初弾を除く）。
    /// 完成槍と別に数えるのは、大槍を<b>先に全部撃つ</b>ため ――
    /// 細槍の途中に混ざると、何本が融合したのか画面から数えなくなる。
    /// </summary>
    int _fusedShotsRemaining;


    /// <summary>組みかけの槍の与ダメージ。0 なら組みかけは無い。</summary>
    float _partialDamage;

    /// <summary>組みかけの槍の形成度（0〜1）。細さに使う。</summary>
    float _partialFraction;

    /// <summary>連射中は撃ち手に唱えモーションを畳ませない。腕が下りてから弾が出ると嘘になる。</summary>
    public override bool IsFiring => _shotsRemaining > 0;

    /// <summary>
    /// 上限まで溜めるのに要る秒数。<b>本数から逆算する。</b>
    /// インスペクタの秒数を直接使うと、本数を変えたときに
    /// 「7本設定なのに5本ぶんの時間しか溜められない」が静かに生まれる。
    /// </summary>
    public override float OverchargeMaxSeconds =>
        Mathf.Max(0.05f, secondsPerProjectile * Mathf.Max(0, maxVolleyCount - 1));

    /// <summary>
    /// 毎秒消費も本数から逆算する。<b>「1本 = staminaPerProjectile」を守るため。</b>
    /// 消費レートを別に持つと、形成時間を詰めた日に1本の値段が勝手に変わる。
    /// </summary>
    public override float OverchargeStaminaPerSecond =>
        staminaPerProjectile / Mathf.Max(0.05f, secondsPerProjectile);

    /// <summary>
    /// 単押しの1本も同じ値段。<b>ここを武器の既定コストのままにすると、
    /// 最初の1本だけが極端に安くなる</b> ―― 「1本 = 20」の約束が
    /// 2本目から始まることになり、連打が溜めより得になってしまう。
    /// </summary>
    public override float CastStaminaCost => staminaPerProjectile;

    public override void Cast(
        Transform caster,
        in PlayerProjectileAimSolution aim,
        float damage,
        float penetration,
        float overcharge01)
    {
        float t = Mathf.Clamp01(overcharge01);
        int full = ResolveFullCount(t);
        float partial = ResolvePartialFraction(t);

        float perShot = damage * volleyDamagePerShot;

        // 完成槍を融合の単位で割る。余りは細槍のまま飛ぶ。
        // 割り算をここで書かず IceSpearFusion に渡しているのは、
        // 同じ式を手元の形成表示と敵の呪文も読むから ――
        // 片方だけ丸め方を変えると、浮かんでいる槍と飛ぶ槍が1本ずれる。
        int fused = IceSpearFusion.ResolveFusedCount(full);
        int normals = IceSpearFusion.ResolveRemainderCount(full);

        // 初弾は<b>渡された解のまま</b>撃つ。ここで解き直すと、予兆が満ちた瞬間と
        // 実際に出る弾のあいだに1フレームぶんのズレが入る。
        // 大槍があるならそれを初弾に回す ―― 一番見せたい一本が、一番正確な線で飛ぶ。
        bool firstIsFused = fused > 0;

        _currentShotFused = firstIsFused;

        PlayerSwordQiProjectile firstProjectile = SpawnProjectile(
            caster,
            in aim,
            firstIsFused ? perShot * IceSpearFusion.StageDamageMultiplier : perShot,
            penetration,
            firstIsFused ? BaseVisualScale * IceSpearFusion.StageScaleMultiplier : BaseVisualScale,
            playCastFeedback: true,
            // 大槍の着弾は重くする。5本ぶんが1点に入ったのだから、
            // 音と爆発が細槍と同じだと、当てたことの意味が返ってこない。
            impactHeaviness01: firstIsFused ? 1f : 0f);

        ApplyArcFlight(firstProjectile, in aim);

        _fusedShotsRemaining = firstIsFused ? fused - 1 : 0;
        _fullShotsRemaining = firstIsFused ? normals : normals - 1;
        _partialFraction = partial;
        _partialDamage = partial > 0f ? perShot * partial : 0f;
        _shotsRemaining = _fusedShotsRemaining
            + Mathf.Max(0, _fullShotsRemaining)
            + (_partialDamage > 0f ? 1 : 0);

        // 初弾で終わりなら連射の枠組みは要らない。
        // コルーチンを回すと、溜めなしの通常撃ちにまで1フレームの遅れが乗る。
        if (_shotsRemaining <= 0)
            return;

        if (_volley != null)
            StopCoroutine(_volley);
        _volley = StartCoroutine(FireRemaining(caster, aim, perShot, penetration));
    }

    void OnDisable()
    {
        // 杖を外した・詠唱ごと消えた。撃ち残しを次の装備へ持ち越さない。
        if (_volley != null)
            StopCoroutine(_volley);
        _volley = null;
        _shotsRemaining = 0;
    }

    /// <param name="fallback">照準文脈が取れないときに使い回す解（撃ち始めの向き）。</param>
    IEnumerator FireRemaining(
        Transform caster,
        PlayerProjectileAimSolution fallback,
        float perShot,
        float penetration)
    {
        var wait = new WaitForSeconds(Mathf.Max(0.01f, volleyIntervalSeconds));

        while (_shotsRemaining > 0)
        {
            yield return wait;

            // 撃ち手が消えた（死亡・シーン遷移）。撃ち残しは捨てる。
            if (caster == null)
                break;

            _shotsRemaining--;

            // 順番は<b>大槍 → 細槍 → 組みかけ</b>。
            // 大槍を先に出し切るのは、何本融合したのかを数えられるようにするため。
            // 組みかけを最後に回すのは、「撃ち切った最後の一本が細い」という読み方を潰さないため。
            bool isFused = _fusedShotsRemaining > 0;
            bool isPartial = !isFused && _fullShotsRemaining <= 0 && _partialDamage > 0f;

            float shotDamage;
            float shotScale;
            float heaviness;

            if (isFused)
            {
                shotDamage = perShot * IceSpearFusion.StageDamageMultiplier;
                shotScale = BaseVisualScale * IceSpearFusion.StageScaleMultiplier;
                heaviness = 1f;
                _fusedShotsRemaining--;
            }
            else if (isPartial)
            {
                shotDamage = _partialDamage;
                // 太さは形成度に連れて細くなる。ダメージが下がったことを
                // 当たる前に見せておかないと、弱かった理由が分からない。
                shotScale = BaseVisualScale * Mathf.Lerp(PartialMinScale, 1f, _partialFraction);
                heaviness = 0f;
                _partialDamage = 0f;
            }
            else
            {
                shotDamage = perShot;
                shotScale = BaseVisualScale;
                heaviness = 0f;
                _fullShotsRemaining--;
            }

            PlayerProjectileAimSolution aim = ResolveCurrentAim(fallback);
            aim = ApplySpread(aim);

            _currentShotFused = isFused;

            PlayerSwordQiProjectile projectile = SpawnProjectile(
                caster, in aim, shotDamage, penetration, shotScale,
                playCastFeedback: false,
                impactHeaviness01: heaviness);

            ApplyArcFlight(projectile, in aim);

            if (playSfxPerShot)
                PlayCastSfxAt(aim.muzzle);
        }

        _shotsRemaining = 0;
        _fusedShotsRemaining = 0;
        _fullShotsRemaining = 0;
        _partialDamage = 0f;
        _volley = null;
    }

    /// <summary>いま撃つならどこへ飛ぶか。文脈が取れなければ撃ち始めの解を使い回す。</summary>
    PlayerProjectileAimSolution ResolveCurrentAim(in PlayerProjectileAimSolution fallback)
    {
        System.Func<PlayerAimPreviewContext> provider = AimContextProvider;
        if (provider == null)
            return fallback;

        PlayerAimPreviewContext context = provider();
        return TrySolveAim(in context, out PlayerProjectileAimSolution solved) ? solved : fallback;
    }

    /// <summary>ばら撒きの角度を乗せる。狙点も同じ線へ引き直さないと弾道と食い違う。</summary>
    PlayerProjectileAimSolution ApplySpread(in PlayerProjectileAimSolution aim)
    {
        if (volleySpreadDegrees <= 0.001f)
            return aim;

        float distance = Vector3.Distance(aim.muzzle, aim.targetPoint);
        Vector3 dir = Quaternion.Euler(
            Random.Range(-volleySpreadDegrees, volleySpreadDegrees),
            Random.Range(-volleySpreadDegrees, volleySpreadDegrees),
            0f) * aim.direction;

        dir.Normalize();
        return new PlayerProjectileAimSolution(aim.muzzle, aim.muzzle + dir * distance, dir);
    }

    /// <summary>
    /// 槍1本ぶんのランダムな弧を決めて弾へ渡す。
    ///
    /// <b>弧は必ず狙点で元の照準線へ戻る。</b>3次ベジェの終点側の制御点を照準線の上に置き、
    /// 狙点を過ぎたあとは照準線の向きへ直進させる ―― 横へ膨らむのは撃ち出しから狙点までの間だけで、
    /// 狙点とその先は予兆の線と同じ。
    ///
    /// 1本ごとに左右・大きさ・縦の振れを引き直すので、連射すると槍が扇状に散ってから狙点へ収束する。
    /// </summary>
    void ApplyArcFlight(PlayerSwordQiProjectile projectile, in PlayerProjectileAimSolution aim)
    {
        if (!arcFlight || projectile == null)
            return;

        // 弧の決め方はウィザードの氷槍と共有（BezierFlightPath）。判定は根元なので tipOffset は 0。
        if (!BezierFlightPath.TryBuildRandomArc(
                aim.muzzle, aim.targetPoint, 0f,
                arcBulgeRatioRange, arcMaxBulgeMeters, arcVerticalRatio, arcMinDistanceMeters,
                out Vector3 control1, out Vector3 control2, out Vector3 end))
            return;

        projectile.SetBezierPath(control1, control2, end);
    }

    /// <summary>
    /// 氷の効果（冷え・着弾の範囲・着弾の氷）を、撃つ前の弾に渡す。アイスウィザードの氷槍と同じ構成。
    ///
    /// 範囲の半径は着弾サークルの基準半径（<b>輪 = 判定</b>）。連射の予兆の輪は、ばらつきを含めて
    /// この範囲を全弾ぶん包むように広げてあるので、輪の外は安全という約束は守られる。
    /// </summary>
    protected override void ConfigureProjectileBeforeLaunch(PlayerSwordQiProjectile projectile)
    {
        bool fused = _currentShotFused;

        // 大槍は『凍らせて止める』技。冷えを一撃で凍る段数にし、凍結時間も伸ばす。
        projectile.SetFrostChill(
            fused ? fusedFrostChillOnHit : frostChillOnHit,
            fused ? fusedFreezeSecondsScale : 1f);

        if (!explodeOnImpact)
            return;

        float radius = fused ? BaseImpactMarkerRadius * fusedImpactAreaScale : BaseImpactMarkerRadius;
        projectile.ConfigureImpactArea(radius, fused ? fusedImpactAreaDamageRatio : impactAreaDamageRatio);
        projectile.SetDestroyOnEnemyHit(true);

        // 氷の材質が空でも、大槍は着弾の手応え（霜の輪は出ないが、止める・揺らす）だけは出す。
        Material iceMaterial = impactIceMaterial;
        if (iceMaterial == null && !fused)
            return;

        float iceRadius = radius * impactIceRadiusScale;
        int spikes = fused ? fusedImpactIceSpikeCount : impactIceSpikeCount;
        float hold = impactIceHoldSeconds;
        AudioClip[] rise = impactIceRiseClips;
        float riseVolume = impactIceRiseVolume;
        AudioClip[] shatter = impactIceShatterClips;
        float shatterVolume = impactIceShatterVolume;
        bool force = fused;
        // 霜の輪の半径は範囲の半径そのもの（氷柱の広がりではなく、判定の縁）。
        float ringRadius = fused && fusedShowRangeRing ? radius : 0f;

        projectile.SetImpactCallback((point, normal) =>
            SpawnImpactIce(point, normal, iceRadius, iceMaterial, spikes, hold, rise, riseVolume, shatter, shatterVolume, force, ringRadius));
    }

    /// <summary>
    /// 着弾の氷を生やす。同じ場所へ続けて当たったときは、IceSpikeBurst が新しく作らず育てる。
    /// 大槍の着弾は、世界を一瞬止めてカメラを揺らす。
    /// </summary>
    void SpawnImpactIce(
        Vector3 point,
        Vector3 surfaceNormal,
        float radius,
        Material material,
        int spikes,
        float hold,
        AudioClip[] rise,
        float riseVolume,
        AudioClip[] shatter,
        float shatterVolume,
        bool force,
        float ringRadius)
    {
        // 同じ場所へ続けて当たったときは、IceSpikeBurst が新しく作らず育てる（連射が 1 つの大きな氷になる）。
        if (material != null)
            IceSpikeBurst.Spawn(point, radius, material, spikes, hold, rise, riseVolume, shatter, shatterVolume, ringRadius, surfaceNormal);

        // 大槍の着弾は、世界を一瞬止めてカメラを揺らす（5 本ぶんが 1 点に入った重さを、画面で返す）。
        if (force)
        {
            if (fusedImpactHitStopSeconds > 0f)
                GameplayHitStop.Play(fusedImpactHitStopSeconds);
            if (fusedImpactShakeAmplitude > 0f)
                GameplayCameraShake.Impulse(fusedImpactShakeAmplitude, fusedImpactShakeSeconds, 28f, 0.9f);
        }
    }


    /// <summary>溜め量を「控えの槍 何本ぶんか」に直した値（0〜maxVolleyCount-1）。</summary>
    /// <summary>
    /// 溜め量を「控えの槍 何本ぶんか」に直した値。
    /// 上限を消してある場合は maxVolleyCount-1 を超えて伸びる
    /// （そのとき maxVolleyCount は上限ではなく『1 周分の本数』になる）。
    /// </summary>
    float ResolveExtraProgress(float overcharge01) =>
        Mathf.Max(0f, overcharge01) * Mathf.Max(0, maxVolleyCount - 1);


    /// <summary>
    /// <b>完成した</b>槍の本数（初弾を含む）。切り捨てで数える。
    /// 端数ぶんは <see cref="ResolvePartialFraction"/> が別に受け持つ。
    /// </summary>
    /// <summary>
    /// <b>完成した</b>槍の本数（初弾を含む）。切り捨てで数える。
    /// 端数ぶんは <see cref="ResolvePartialFraction"/> が別に受け持つ。
    /// </summary>
    int ResolveFullCount(float overcharge01)
    {
        // 浮動小数の誤差で「ちょうど1本ぶん」が 0.9999 になるのを拾う。
        // 溜めなし: 押したら決まった本数（ウィザードと同じ）
        if (!UsesOvercharge)
            return Mathf.Max(1, fixedVolleyCount);

        int extra = Mathf.FloorToInt(ResolveExtraProgress(overcharge01) + 1e-4f);
        int count = 1 + Mathf.Max(0, extra);

        // 上限なしなら本数を止めない。止めるのはスタミナ（1本あたりの値段）だけ。
        return OverchargeUncapped
            ? count
            : Mathf.Clamp(count, 1, Mathf.Max(1, maxVolleyCount));
    }


    /// <summary>
    /// 組みかけの槍の形成度（0〜1）。0 なら組みかけは無い。
    ///
    /// <b>組みかけも撃つ。</b>離した瞬間に組みかけを捨てると、
    /// そこへ注いだスタミナが黙って消える ―― プレイヤーから見れば
    /// 「早く離しすぎて損した」ではなく「取られた」になる。
    /// 形成度ぶんの威力で撃たせれば、注いだスタミナは常に弾になって出ていく。
    ///
    /// しきい値を置かずに端数をそのまま使うのは、<b>形成 VFX と式を1つにする</b>ため。
    /// 「ここから下は飛ばない」を片方だけが知っていると、
    /// 手元に浮かんでいる槍が飛ばない回ができて、予告が嘘になる。
    /// </summary>
    /// <summary>
    /// 組みかけの槍の形成度（0〜1）。0 なら組みかけは無い。
    ///
    /// <b>組みかけも撃つ。</b>離した瞬間に組みかけを捨てると、
    /// そこへ注いだスタミナが黙って消える ―― プレイヤーから見れば
    /// 「早く離しすぎて損した」ではなく「取られた」になる。
    /// 形成度ぶんの威力で撃たせれば、注いだスタミナは常に弾になって出ていく。
    /// </summary>
    float ResolvePartialFraction(float overcharge01)
    {
        if (!UsesOvercharge)
            return 0f;

        // 上限ありのときだけ、溜め切ったら端数は無い（全部完成している）。
        if (!OverchargeUncapped && ResolveFullCount(overcharge01) >= maxVolleyCount)
            return 0f;

        float progress = ResolveExtraProgress(overcharge01);
        return Mathf.Clamp01(progress - Mathf.FloorToInt(progress + 1e-4f));
    }


    /// <summary>
    /// 連射は「1点」ではなく「このあたり一帯」に来る。
    /// 肥大化ぶんの倍率ではなく、ばら撒きの範囲を告知する倍率を使う。
    /// </summary>
    protected override float ResolveImpactMarkerRadius()
    {
        float t = Mathf.Clamp01(PreviewOvercharge01);
        float radius = BaseImpactMarkerRadius * Mathf.Lerp(1f, volleyMarkerMultiplier, t);

        // 大槍を含む溜めなら、輪は大槍の範囲を包む大きさにする。ばらつきの余白（1.15）を見込む ――
        // 輪の外は安全、という約束を大槍でも守る。
        if (explodeOnImpact && IceSpearFusion.ResolveFusedCount(ResolveFullCount(t)) > 0)
            radius = Mathf.Max(radius, BaseImpactMarkerRadius * fusedImpactAreaScale * 1.15f);

        return radius;
    }

    /// <summary>
    /// 範囲攻撃の半径は<b>ここでは決めない</b>（0 を返す）。
    ///
    /// この値を使うのは基底の Cast だが、氷槍は Cast を丸ごと置き換えている。
    /// 着弾の範囲・冷え・氷は <see cref="ConfigureProjectileBeforeLaunch"/> が弾ごとに渡す。
    /// 範囲の半径は着弾サークルの基準半径（impactMarkerRadius）で、連射の予兆の輪
    /// （<see cref="ResolveImpactMarkerRadius"/>）はばらつきを含めてその範囲を包むように広げてある。
    /// </summary>
    protected override float ResolveImpactAreaRadius(float overcharge01) => 0f;


    /// <summary>完成した槍の本数（初弾込み）。検証・UI 用。</summary>
    public int ResolveStockedCount(float overcharge01) => ResolveFullCount(overcharge01);

    /// <summary>これから実際に飛ぶ弾数（組みかけの1本を含む）。</summary>
    public int ResolveFiredCount(float overcharge01) =>
        ResolveFullCount(overcharge01) + (ResolvePartialFraction(overcharge01) > 0f ? 1 : 0);

    /// <summary>組みかけの形成度（0〜1）。検証・UI 用。</summary>
    public float ResolvePartial(float overcharge01) => ResolvePartialFraction(overcharge01);
}
