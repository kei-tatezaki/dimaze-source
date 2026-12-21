using UnityEngine;

/// <summary>
/// 弾を1発撃つ杖呪文。ファイアボルトなど、まっすぐ飛ぶ魔法はこれで賄える。
///
/// 弾はスキル系と同じ <see cref="PlayerSwordQiProjectile"/> を使う。
/// この弾はヒット時に <c>AsSkillDamage()</c> を立てるので、
/// 幽霊系（スキルでしか倒せない敵）にもちゃんと通る。
///
/// <b>溜めの見返りは「1発を育てる」。</b>スタミナを注いだぶん弾が膨らみ、威力が上がる。
/// 溜めきった1発を当てるか外すかの博打になるので、外したときの損も大きい ――
/// これが火の性格で、氷（<see cref="PlayerStaffVolleySpell"/>）とはここで分かれる。
/// </summary>
[DisallowMultipleComponent]
public class PlayerStaffProjectileSpell : PlayerStaffSpell
{
    [Header("弾")]
    [SerializeField] PlayerSwordQiProjectile projectilePrefab;

    [Tooltip("ON: 魔法の弾として撃つ。敵の構え（バンジャなど）に斬り落とされ、当たっても魔法扱い（バンジャは怯まない）。\n"
        + "スキルの氷槍・火球（SpawnIceSpear/SpawnFireBolt）と同じ線引き。")]
    [SerializeField] bool cuttableByEnemyGuard = true;

    [Tooltip("弾速（m/s）。魔法の弾は『避けるかどうかを一瞬で決めさせる』速さが要る。\n"
        + "18 では歩いて避けられるので、30 以上を基準にする。\n\n"
        + "<b>溜めが長い＝弾が遅い、ではない。</b>溜めは『撃つ前に読ませる時間』、"
        + "弾速は『撃った後に避けさせる時間』で、別々の値段。両方遅くすると当たらない技になる。")]
    [SerializeField, Min(0.1f)] float projectileSpeed = 34f;
    [SerializeField, Min(0.2f)] float projectileLifetimeSeconds = 2.6f;

    [Tooltip("射程（m）。弾はここまで飛んだら消える。予兆の線と着弾サークルもここで打ち切る。\n\n"
        + "<b>射程は弾速と寿命から間接的に決めない。</b>弾速を上げただけで射程まで伸びると、"
        + "『速くして避けにくくする』調整のたびに部屋の端から端まで届く武器に化ける。"
        + " 弾速は避けさせる時間、射程は踏み込ませる距離 ―― 別々の値段として持つ。\n\n"
        + "基準は氷柱部屋の直径（通路の口から反対側の通路の口まで 約31.4m）。"
        + " 通路に籠もって部屋の奥まで一方的に撃ち抜けないよう、部屋1つぶんで止める。")]
    [SerializeField, Min(1f)] float maxRangeMeters = 32f;
    [SerializeField, Min(0.1f)] float visualScale = 1f;

    [Header("溜めきったときの見返り（肥大化）")]
    [Tooltip("溜め上限での与ダメージ倍率。")]
    [SerializeField, Min(1f)] float overchargeDamageMultiplier = 2.2f;

    [Tooltip("溜め上限での弾の大きさ倍率。当たり判定も一緒に大きくなる（見た目だけ膨らむと嘘になる）。")]
    [SerializeField, Min(1f)] float overchargeScaleMultiplier = 1.8f;

    [Tooltip("溜め上限での着弾サークル倍率。大きい弾は当たる範囲も広いので、予兆も太らせる。")]
    [SerializeField, Min(1f)] float overchargeMarkerMultiplier = 1.6f;

    [Header("予兆")]
    [Tooltip("着弾サークルの半径（m）。実際の爆発範囲ではなく『このへんに来る』の目安。")]
    [SerializeField, Min(0.15f)] float impactMarkerRadius = 0.7f;

    /// <summary>
    /// いま予兆に反映すべき溜め量。撃ち手が毎フレーム書き込む。
    ///
    /// <b>予兆の輪は溜めと一緒に太らないといけない。</b>
    /// 弾だけ大きくして予兆を据え置くと、「輪の外なら安全」という約束が破れる ――
    /// 予兆は避ける側との契約なので、実弾より小さい輪は無いより悪い。
    /// </summary>
    public float PreviewOvercharge01 { get; set; }

    /// <summary>弾が届く最大距離。予兆もここで打ち切る。</summary>
    float MaxRange => projectileSpeed * EffectiveLifetimeSeconds;

    /// <summary>
    /// 実際に弾へ渡す寿命。<b>射程から逆算した秒数</b>と、インスペクタの寿命の短いほう。
    /// 予兆（<see cref="MaxRange"/>）も実弾もこの1つを通るので、線の端と弾の消える点はずれない。
    /// </summary>
    float EffectiveLifetimeSeconds =>
        Mathf.Min(projectileLifetimeSeconds, maxRangeMeters / Mathf.Max(0.1f, projectileSpeed));

    [Header("発射音")]
    [Tooltip("発射の瞬間に鳴らす。複数入れるとランダムで選ばれる。空なら無音。\n" +
             "通常攻撃として連射されるので、400ms 以内の短い音が向く。")]
    [SerializeField] AudioClip[] castSfxClips;
    [SerializeField, Range(0f, 1f)] float castSfxVolume = 0.85f;
    [Tooltip("連射時の機械的な聞こえを防ぐピッチ揺らぎ。±5% 程度が目安。")]
    [SerializeField, Range(0.85f, 1.15f)] float castSfxPitchMin = 0.95f;
    [SerializeField, Range(0.85f, 1.15f)] float castSfxPitchMax = 1.05f;

    [Header("飛翔ループ音")]
    [Tooltip("弾が飛んでいる間ずっと鳴らす音。弾に AudioSource を足して鳴らす。空なら無音。\n" +
             "複数の弾が重なると濁るので、音量は控えめ（0.2〜0.3）にすること。")]
    [SerializeField] AudioClip flightLoopClip;
    [SerializeField, Range(0f, 1f)] float flightLoopVolume = 0.25f;
    [Tooltip("この距離を超えると聞こえなくなる。短めにすると弾が増えても煩くならない。")]
    [SerializeField, Min(1f)] float flightLoopMaxDistance = 14f;

    [Header("発射エフェクト")]
    [Tooltip("発射の瞬間に出す VFX。空なら出さない。")]
    [SerializeField] GameObject castVfxPrefab;
    [SerializeField, Min(0.1f)] float castVfxLifetimeSeconds = 2f;

    public override bool TryBuildAimPreview(
        in PlayerAimPreviewContext context,
        out PlayerSkillAimPreview preview)
    {
        preview = default;

        if (!TrySolveAim(in context, out PlayerProjectileAimSolution solution))
            return false;

        Vector3 impact = ResolveImpactPoint(in context, in solution);
        float distance = Vector3.Distance(solution.muzzle, impact);

        preview = new PlayerSkillAimPreview(
            PlayerSkillAimPreviewKind.Straight,
            solution.muzzle,
            impact,
            solution.direction * projectileSpeed,
            0f,
            Mathf.Max(0.05f, distance / Mathf.Max(0.1f, projectileSpeed)),
            ResolveImpactMarkerRadius());

        return true;
    }

    /// <summary>
    /// 予兆の終点を、線上で最初の敵の体で止めるか。<b>弾が最初の敵で砕ける呪文は true</b>（火・氷槍とも）。
    /// 貫通する弾を持つ呪文を作るときだけ false にする。
    /// </summary>
    protected virtual bool PreviewStopsAtEnemy => true;

    /// <summary>溜めを掛ける前の着弾サークル半径（インスペクタの値）。</summary>
    protected float BaseImpactMarkerRadius => impactMarkerRadius;

    /// <summary>溜めに応じて太る着弾サークル。既定は肥大化ぶん。</summary>
    protected virtual float ResolveImpactMarkerRadius() =>
        impactMarkerRadius * Mathf.LerpUnclamped(1f, overchargeMarkerMultiplier, Mathf.Max(0f, PreviewOvercharge01));

    /// <summary>
    /// 弾が実際に止まる点。<b>壁か、線上で最初の敵の体</b>のどちらか近いほう。
    /// 弾は最初の敵で砕けるので、敵を数えないと、敵に重ねて撃ったのに予兆の輪だけが敵の後ろに出る
    /// （<see cref="PlayerAimUtility.ResolveStraightImpactPoint"/>）。壺は数えない（弾は壺では止まらず、壊しながら進む）。
    /// </summary>
    Vector3 ResolveImpactPoint(in PlayerAimPreviewContext context, in PlayerProjectileAimSolution solution)
    {
        Transform ownerRoot = context.casterTransform != null ? context.casterTransform.root : null;
        return PlayerAimUtility.ResolveStraightImpactPoint(
            solution.muzzle, solution.direction, MaxRange, 0.18f, ownerRoot, PreviewStopsAtEnemy);
    }

    public override void Cast(
        Transform caster,
        in PlayerProjectileAimSolution aim,
        float damage,
        float penetration,
        float overcharge01)
    {
        // 上限を消した呪文では 1 を超えてくる。<b>ここで丸めない。</b>
        // 丸めると、スタミナを注ぎ続けても弾が育たない区間が生まれ、
        // 「払ったのに何も返ってこない」になる。
        float t = Mathf.Max(0f, overcharge01);

        // 溜めた分だけ育つ1発。大きさと威力を同じ t で動かすのは、
        // 「見た目の大きさ＝痛さ」を守るため ―― 見て分かる大きさは、避ける側への予告でもある。
        // 着弾の音と爆発も同じ t で重くする。
        SpawnProjectile(
            caster,
            in aim,
            damage * Mathf.LerpUnclamped(1f, overchargeDamageMultiplier, t),
            penetration,
            visualScale * Mathf.LerpUnclamped(1f, overchargeScaleMultiplier, t),
            playCastFeedback: true,
            impactHeaviness01: t,
            // 予兆の輪と<b>同じ半径</b>を弾へ渡す。輪を描いておいて
            // 中に判定が無いのは、予兆が無いより悪い。
            impactAreaRadius: ResolveImpactAreaRadius(t));
    }

    /// <summary>
    /// 着弾で巻き込む半径。既定は<b>予兆の着弾サークルと同じ</b>。
    ///
    /// <see cref="ResolveImpactMarkerRadius"/> と式を揃えてあるが、引数で t を受けるのは
    /// 発射の瞬間に<b>確定した溜め量</b>を使うため ―― 予兆用の
    /// <see cref="PreviewOvercharge01"/> は撃ち手が毎フレーム書き込む値なので、
    /// 発射経路がそれに依存すると、予兆を出さない撃ち方を追加した日に黙って壊れる。
    ///
    /// 輪が『このへんに来る』ではなく『この範囲を爆破する』を意味しない呪文
    /// （氷のばら撒きなど）は 0 を返すこと。
    /// </summary>
    protected virtual float ResolveImpactAreaRadius(float overcharge01) =>
        impactMarkerRadius * Mathf.LerpUnclamped(
            1f, overchargeMarkerMultiplier, Mathf.Max(0f, overcharge01));



    /// <summary>
    /// 弾1発ぶんの生成。連射する呪文はこれを間隔を空けて何度も呼ぶ。
    /// </summary>
    /// <param name="scale">この弾の見た目・当たり判定の倍率（<c>visualScale</c> 込みの最終値）。</param>
    /// <param name="playCastFeedback">発射音と発射 VFX を出すか。連射では初弾だけ true にしないと音が潰れる。</param>
    /// <summary>
    /// 弾1発ぶんの生成。連射する呪文はこれを間隔を空けて何度も呼ぶ。
    /// </summary>
    /// <param name="scale">この弾の見た目・当たり判定の倍率（<c>visualScale</c> 込みの最終値）。</param>
    /// <param name="playCastFeedback">発射音と発射 VFX を出すか。連射では初弾だけ true にしないと音が潰れる。</param>
    /// <param name="impactHeaviness01">
    /// この弾の育ち具合（0=素撃ち, 1=溜め上限）。着弾音の重さと爆発の大きさに使われる。
    /// 溜めても肥大化しない呪文（氷槍）は 0 のままでよい ―― 本数が増えただけで
    /// 1発の重さは変わっていないので、音だけ重くすると嘘になる。
    /// </param>
    /// <summary>
    /// 弾1発ぶんの生成。連射する呪文はこれを間隔を空けて何度も呼ぶ。
    /// </summary>
    /// <param name="scale">この弾の見た目・当たり判定の倍率（<c>visualScale</c> 込みの最終値）。</param>
    /// <param name="playCastFeedback">発射音と発射 VFX を出すか。連射では初弾だけ true にしないと音が潰れる。</param>
    /// <param name="impactHeaviness01">
    /// この弾の育ち具合（0=素撃ち, 1=溜め上限）。着弾音の重さと爆発の大きさに使われる。
    /// 溜めても肥大化しない呪文（氷槍）は 0 のままでよい ―― 本数が増えただけで
    /// 1発の重さは変わっていないので、音だけ重くすると嘘になる。
    /// </param>
    /// <param name="impactAreaRadius">
    /// 着弾で巻き込む半径（m）。0 で点当たり。
    /// <b>予兆の輪と同じ値を渡すこと</b> ―― 輪と判定が違うのは、輪が無いより悪い。
    /// </param>
    protected PlayerSwordQiProjectile SpawnProjectile(
        Transform caster,
        in PlayerProjectileAimSolution aim,
        float damage,
        float penetration,
        float scale,
        bool playCastFeedback,
        float impactHeaviness01 = 0f,
        float impactAreaRadius = 0f)
    {
        if (projectilePrefab == null)
        {
            Debug.LogError(
                $"[{GetType().Name}] '{name}' に弾プレハブが未設定のため発射できません。", this);
            return null;
        }

        Vector3 fallbackForward = caster != null ? caster.forward : Vector3.forward;

        // 上下を保つ。杖の弾も空へ撃てる。
        Vector3 dir = aim.direction;
        if (dir.sqrMagnitude < 1e-6f)
            dir = fallbackForward;
        if (dir.sqrMagnitude < 1e-6f)
            return null;
        dir.Normalize();

        Quaternion aimRotation = PlayerAimUtility.BuildAimRotation(dir, fallbackForward);

        // <b>銃口そのものから出す。</b>ここに独自のオフセットを足してはいけない ――
        // 向きは銃口から狙点へ引いた線なので、生成点をずらした分だけ弾は狙点を外す。
        Vector3 spawnPos = aim.muzzle;

        PlayerSwordQiProjectile projectile = Instantiate(projectilePrefab, spawnPos, aimRotation);
        if (projectile == null)
            return null;

        projectile.MarkCuttableByMagicGuard(cuttableByEnemyGuard);

        if (!Mathf.Approximately(scale, 1f))
            projectile.transform.localScale *= scale;

        projectile.SetImpactHeaviness(impactHeaviness01);

        // 範囲は Launch より<b>先に</b>渡す。Launch は至近距離の取りこぼし防止で
        // その場で当てにいくことがあり、後から渡すと初回だけ爆発しない回が出る。
        if (impactAreaRadius > 0.01f)
            projectile.ConfigureImpactArea(impactAreaRadius);

        // 呪文ごとの追加設定（冷え・着弾の氷など）。<b>Launch より先</b>に渡す。
        ConfigureProjectileBeforeLaunch(projectile);

        projectile.Launch(caster, dir, damage, projectileSpeed, EffectiveLifetimeSeconds, penetration);

        // 撃った瞬間。魔法陣があれば強く光らせる。連射なら 1 発ごとに呼ばれ、撃つ速さは魔法陣が合図の間隔から測る。
        // 大きい弾（融合した槍）ほど強く光らせる。
        MagicCircleController.TryGet(caster)?.Pulse(0.75f + 0.25f * Mathf.Clamp01(impactHeaviness01));
        // 撃った反動（カメラを撃った向きと逆へ押し戻す。連射は 1 発ごとを弱める。重い弾ほど強い）。
        PlayerCastRecoil.Fire(dir, Mathf.Clamp01(impactHeaviness01));

        AttachFlightLoop(projectile.gameObject);

        if (playCastFeedback)
            PlayCastFeedback(spawnPos, aimRotation);

        return projectile;
    }


    /// <summary>連射などで、音だけを追加で鳴らしたいとき用。</summary>
    protected void PlayCastSfxAt(Vector3 position) => PlayCastSfx(position);

    /// <summary>弾の基本スケール（インスペクタの visualScale）。</summary>
    protected float BaseVisualScale => visualScale;

    /// <summary>飛んでいる間ずっと鳴るループ音を弾自身に持たせる（弾と一緒に消える）。</summary>
    void AttachFlightLoop(GameObject projectileObject)
    {
        if (flightLoopClip == null || projectileObject == null)
            return;

        AudioSource source = projectileObject.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(source);
        source.clip = flightLoopClip;
        source.loop = true;
        source.volume = flightLoopVolume;
        source.spatialBlend = 1f; // 完全な 3D。距離で減衰させる
        source.rolloffMode = AudioRolloffMode.Linear;
        source.maxDistance = flightLoopMaxDistance;
        source.playOnAwake = false;
        source.Play();
    }

    /// <summary>
    /// 弾を撃つ直前に、呪文ごとの設定を渡す口。既定は何もしない。
    ///
    /// <b>Launch の後では間に合わない設定がある。</b>Launch は至近距離の取りこぼし防止で
    /// その場で当てにいくことがあり、冷え・範囲・着弾の演出を後から渡すと、
    /// 至近で当てた初回だけ効かない（範囲を Launch より先に渡しているのと同じ理由）。
    /// </summary>
    protected virtual void ConfigureProjectileBeforeLaunch(PlayerSwordQiProjectile projectile) { }


    void PlayCastFeedback(Vector3 position, Quaternion rotation)
    {
        PlayCastSfx(position);

        if (castVfxPrefab == null)
            return;

        GameObject vfx = Instantiate(castVfxPrefab, position, rotation);
        if (vfx != null)
            Destroy(vfx, castVfxLifetimeSeconds);
    }

    void PlayCastSfx(Vector3 position)
    {
        if (castSfxClips == null || castSfxClips.Length == 0)
            return;

        AudioClip clip = castSfxClips.Length == 1
            ? castSfxClips[0]
            : castSfxClips[Random.Range(0, castSfxClips.Length)];

        CombatOneShotAudio.PlayAtPoint(clip, position, castSfxVolume, castSfxPitchMin, castSfxPitchMax);
    }
}
