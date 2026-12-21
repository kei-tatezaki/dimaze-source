using UnityEngine;

/// <summary>
/// 氷の槍を撃つスキル効果。
///
/// <b>ファイアボルトと別クラスにした理由。</b>
/// 撃つ物が違うのではなく、<b>撃ち方の思想</b>が違う。火の弾は「見てから避けられる速さ」を
/// 上限に置いているが、氷槍は溜めきった1本を<b>避ける猶予ごと撃ち抜く</b>技として置く ――
/// 長い詠唱で予兆を晒す代わりに、放たれた後は反応で避けられない。
/// この釣り合いは弾速の初期値と発射演出に埋まっているので、
/// 同じクラスの別アセットにすると「数値を戻すと別物になる」壊れ方をする。
///
/// 照準の解き方はファイアボルトと同じ ―― 銃口を決めてから銃口基準で解く。
/// 撃ち手の体の原点から解くと、肩や杖先との差だけ弾道が下を向く。
/// 予兆（<see cref="TryBuildAimPreview"/>）も同じ式を通すので、線と弾は必ず一致する。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_SpawnIceSpear", menuName = "Combat/Skill Effects/Spawn Ice Spear")]
public class SpawnIceSpearSkillEffect : PlayerSkillEffect, IPlayerSkillAimPreviewSource, IScrollSpell, IPlayerSkillChargeVisualSource
{
    [Header("弾")]
    [SerializeField] PlayerSwordQiProjectile projectilePrefab;
    [Tooltip("弾速（m/s）。氷槍は『見てから避ける』を成立させない速さに置く ――"
        + " 避ける判断は詠唱中の予兆で済ませてもらう設計なので、"
        + " 火の弾（34）より明確に速い 55 以上を基準にする。")]
    [SerializeField, Min(0.1f)] float projectileSpeed = 62f;
    [SerializeField, Min(0.2f)] float projectileLifetimeSeconds = 1.8f;
    [SerializeField, Min(0.1f)] float visualScale = 1f;

    [Tooltip("この弾の育ち具合（0=素撃ち, 1=溜め上限）。着弾音の重さと爆発の大きさに使われる。\n\n"
        + "<b>弾を大きくしたらここも上げること。</b>大きさだけ変えて音が据え置きだと、"
        + "大きさのほうが嘘に聞こえる ―― 『大きい＝痛い』は目より先に耳が受け取る。\n\n"
        + "弾のスケールから逆算しないのは、基準サイズが何倍なのかを"
        + "知っているのが撃つ側だけだから。")]
    [SerializeField, Range(0f, 1f)] float impactHeaviness01;

    [Header("狙い")]
    [Tooltip("銃口の決め方と狙点の解き方。予兆と実弾はここを共有する。")]
    [SerializeField] PlayerProjectileAimSettings aim = new()
    {
        muzzleMode = PlayerSkillMuzzleMode.Auto,
        aimMaxDistance = 110f,
        minAimDistance = 2.5f,
        maxPitchDegrees = 82f,
    };

    [Header("ダメージ")]
    [Tooltip("ON: 魔法の弾として撃つ。敵の構え（バンジャなど）に斬り落とされる。")]
    [SerializeField] bool cuttableByEnemyGuard = true;
    [SerializeField] bool useResolvedSkillDamage = true;
    [SerializeField, Min(0.05f)] float overrideDamage = 26f;

    [Header("一斉射と冷え")]
    [Tooltip("1 回で撃つ槍の本数。敵の氷槍（小さい槍 3 本）と同じにする。ダメージは 1 本ずつ入る。")]
    [SerializeField, Min(1)] int volleyCount = 1;
    [Tooltip("槍どうしの左右の開き（度）。")]
    [SerializeField, Range(0f, 20f)] float volleySpreadDegrees = 4f;
    [Tooltip("一斉射の 1 本ごとの間隔（秒）。0 なら同時に出す。0 より大きいと、ウィザードの氷槍のように 1 本ずつ、撃つたびに狙い直して出す（2026-10-14）。")]
    [SerializeField, Min(0f)] float volleyIntervalSeconds;
    [Tooltip("当たった敵に付ける冷えの段数（FrostStatus。2 段で凍結）。0 なら付けない。")]
    [SerializeField, Min(0)] int frostChillOnHit;

    [Header("弧を描く軌道")]
    [Tooltip("ON: 槍が直線ではなく、1 本ごとにランダムな弧を描いて飛ぶ（杖の氷槍・ウィザードの氷槍と同じ弧）。\n\n"
        + "<b>弧は必ず狙点で照準線へ戻る</b>ので、着弾の予兆は嘘にならない。")]
    [SerializeField] bool arcFlight = true;

    [Tooltip("弧の膨らみの大きさ。狙点までの距離に対する比で、1 本ごとにこの範囲から選ぶ。")]
    [SerializeField] Vector2 arcBulgeRatioRange = new Vector2(0.04f, 0.10f);

    [Tooltip("弧の膨らみの上限（m）。")]
    [SerializeField, Min(0f)] float arcMaxBulgeMeters = 1.6f;

    [Tooltip("膨らむ向きの縦成分。0 なら真横（左右）だけ。")]
    [SerializeField, Range(0f, 1f)] float arcVerticalRatio = 0.35f;

    [Tooltip("狙点がこれより近いと弧を描かず直進する（m）。")]
    [SerializeField, Min(0f)] float arcMinDistanceMeters = 3f;

    [Header("発射の冷気")]
    [Tooltip("放った瞬間に銃口へ散らす氷片の数。0 で無し。\n\n"
        + "速い弾は『飛んでいる姿』がほぼ見えないので、"
        + "撃った実感は<b>撃った場所に残る物</b>で作るしかない。")]
    [SerializeField, Range(0, 40)] int muzzleBurstCount = 18;
    [SerializeField] Color muzzleBurstColor = new(0.55f, 0.85f, 1f, 1f);
    [SerializeField, Min(0.05f)] float muzzleBurstLifetimeSeconds = 0.45f;

    [Header("予兆")]
    [Tooltip("着弾サークルの半径（m）。範囲攻撃の半径もこれ（輪 = 判定）。")]
    [SerializeField, Min(0.15f)] float impactMarkerRadius = 0.7f;

    [Header("着弾の範囲攻撃（2026-10-03）")]
    [Tooltip("ON: 最初に当たった敵・壁・床で砕けて、着弾サークルの中の敵を全部巻き込む（冷えも全員に）。\n"
        + "OFF: 従来どおり貫通する点当たり。")]
    [SerializeField] bool explodeOnImpact = true;
    [Tooltip("着弾で地面から生やす氷の材質（空なら生やさない）。敵の氷槍と同じ M_FrostShell。")]
    [SerializeField] Material impactIceMaterial;
    [Tooltip("氷の広さ（着弾サークルの半径に対する倍率）。")]
    [SerializeField, Range(0.3f, 1.5f)] float impactIceRadiusScale = 0.85f;
    [SerializeField, Range(3, 24)] int impactIceSpikeCount = 11;
    [SerializeField, Min(0.1f)] float impactIceHoldSeconds = 0.6f;
    [SerializeField] AudioClip[] impactIceRiseClips;
    [SerializeField, Range(0f, 1f)] float impactIceRiseVolume = 0.7f;
    [SerializeField] AudioClip[] impactIceShatterClips;
    [SerializeField, Range(0f, 1f)] float impactIceShatterVolume = 0.4f;

    /// <summary>弾が届く最大距離。予兆の線もここで打ち切る。</summary>
    float MaxRange => projectileSpeed * projectileLifetimeSeconds;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        if (projectilePrefab == null)
        {
            Debug.LogError(
                $"[SpawnIceSpearSkillEffect] '{name}' に弾プレハブが未設定のため発射を中止しました。", this);
            return;
        }

        PlayerAimPreviewContext aimContext = context.ToAimPreviewContext();
        if (!TrySolveAim(in aimContext, out PlayerProjectileAimSolution solution))
            return;
        // 溜めで掲げた槍があれば、その位置から撃つ（1 本目）。
        solution = context.ApplyMuzzleOverride(in solution);

        Quaternion aimRotation = PlayerAimUtility.BuildAimRotation(
            solution.direction,
            context.casterTransform != null ? context.casterTransform.forward : Vector3.forward);

        float damage = useResolvedSkillDamage
            ? context.resolvedDamage
            : Mathf.Max(0.05f, overrideDamage);

        // 長押しで注ぎ込んだ段階ぶん大きくする（見た目・当たり・着弾の輪）。威力は呼ぶ側で掛け済み。
        float size = context.chargeSizeScale > 0.01f ? context.chargeSizeScale : 1f;
        _payoffLevel = Mathf.Max(1, context.chargeLevel);
        // 1 本ずつ出す一斉射は、撃ち手（PlayerSwordQiSkill）に時間を任せる。1 本目はこの場で出す。
        int shots = Mathf.Max(1, volleyCount);
        if (shots > 1 && volleyIntervalSeconds > 0.001f && context.caster != null)
        {
            SpawnVolley(in solution, aimRotation, context.casterTransform, damage, size, 0);
            context.caster.StartCoroutine(FireRestOfVolley(context, damage, size));
        }
        else
            SpawnVolley(in solution, aimRotation, context.casterTransform, damage, size);

        // 撃った瞬間。魔法陣があれば強く光らせる（長押し連射なら発ごとに呼ばれ、撃つ速さは魔法陣が測る）。
        MagicCircleController.TryGet(context.casterTransform)?.Pulse(1f);
        // 撃った反動。溜めた槍ほど重く。
        PlayerCastRecoil.Fire(solution.direction, Mathf.Clamp01(0.2f + 0.2f * (size - 1f)));
    }

    /// <summary>
    /// 決まった位置・向きから撃つ（魔法のスクロールなど、プレイヤーの体やカメラの照準を通さない撃ち手用。2026-10-06）。
    /// 弾の中身（威力の扱い・冷え・範囲・弧・バンジャに斬られる）は <see cref="Execute"/> と同じ。
    /// 撃ち手の魔法陣のパルスと反動は呼ばない（撃っているのはプレイヤーの体ではないので）。
    /// </summary>
    /// <param name="owner">弾の持ち主（味方判定・自分に当たらないための根）。プレイヤーを渡す。</param>
    /// <param name="damage">1 本の威力（流れ・層の倍率は呼ぶ側で掛けておく）。useResolvedSkillDamage が OFF なら overrideDamage を使う。</param>
    public bool FireFrom(Vector3 muzzle, Vector3 direction, Transform owner, float damage)
    {
        if (projectilePrefab == null)
        {
            Debug.LogError(
                $"[SpawnIceSpearSkillEffect] '{name}' に弾プレハブが未設定のため発射を中止しました。", this);
            return false;
        }

        if (direction.sqrMagnitude < 1e-6f)
            return false;

        direction.Normalize();
        Transform ownerRoot = owner != null ? owner.root : null;
        Vector3 target = PlayerAimUtility.ResolveStraightImpactPoint(
            muzzle, direction, MaxRange, 0.18f, ownerRoot, stopsAtEnemy: true);
        var solution = new PlayerProjectileAimSolution(muzzle, target, direction);
        Quaternion aimRotation = PlayerAimUtility.BuildAimRotation(direction, direction);

        _payoffLevel = 1;
        float resolved = useResolvedSkillDamage ? damage : Mathf.Max(0.05f, overrideDamage);
        SpawnVolley(in solution, aimRotation, owner, resolved);
        return true;
    }

    /// <summary>スクロールから撃つ（魔法陣の中心から、狙った向きへ）。</summary>
    public bool CastFromScroll(in ScrollSpellCast cast) =>
        FireFrom(cast.origin, cast.direction, cast.owner, cast.damage);

    /// <summary>範囲魔法ではない（着弾の輪はあるが、魔法陣を地面で広げる対象ではない）。</summary>
    public float ScrollAreaRadius => 0f;

    /// <summary>
    /// 2 本目以降を 1 本ずつ出す。撃つたびに、そのときの照準と手の位置で狙い直す（ウィザードの氷槍と同じ）。
    /// 間は魔法陣を出したままにして、1 本ごとに光らせる。
    /// </summary>
    System.Collections.IEnumerator FireRestOfVolley(PlayerSkillEffectContext context, float damage, float size)
    {
        int shots = Mathf.Max(1, volleyCount);
        for (int shot = 1; shot < shots; shot++)
        {
            float waited = 0f;
            while (waited < volleyIntervalSeconds)
            {
                if (context.casterTransform == null)
                    yield break;
                MagicCircleController.TryGet(context.casterTransform)?.Sustain(0.12f);
                waited += Time.deltaTime;
                yield return null;
            }

            if (context.casterTransform == null)
                yield break;

            PlayerAimPreviewContext aimContext = context.ToAimPreviewContext();
            if (!TrySolveAim(in aimContext, out PlayerProjectileAimSolution solution))
                continue;

            Quaternion aimRotation = PlayerAimUtility.BuildAimRotation(solution.direction, context.casterTransform.forward);
            SpawnVolley(in solution, aimRotation, context.casterTransform, damage, size, shot);
            MagicCircleController.TryGet(context.casterTransform)?.Pulse(0.8f);
            PlayerCastRecoil.Fire(solution.direction, Mathf.Clamp01(0.2f + 0.2f * (size - 1f)));
        }
    }

    /// <param name="onlyShot">0 以上なら、一斉射のうちその 1 本だけを出す（1 本ずつ出すとき）。</param>
    int _payoffLevel = 1;

    void SpawnVolley(in PlayerProjectileAimSolution solution, Quaternion aimRotation, Transform owner, float damage, float size = 1f, int onlyShot = -1)
    {
        int shots = Mathf.Max(1, volleyCount);
        for (int shot = 0; shot < shots; shot++)
        {
            if (onlyShot >= 0 && shot != onlyShot)
                continue;
            float yaw = shots > 1 ? (shot - (shots - 1) * 0.5f) * volleySpreadDegrees : 0f;
            Vector3 direction = Mathf.Abs(yaw) > 0.001f
                ? Quaternion.AngleAxis(yaw, Vector3.up) * solution.direction
                : solution.direction;

            PlayerSwordQiProjectile projectile = Instantiate(
                projectilePrefab,
                solution.muzzle,
                PlayerAimUtility.BuildAimRotation(direction, aimRotation * Vector3.forward));
            if (projectile == null)
                continue;

            projectile.MarkCuttableByMagicGuard(cuttableByEnemyGuard);
            projectile.SetFrostChill(frostChillOnHit);

            if (explodeOnImpact)
            {
                // 輪 = 判定。予兆の着弾サークルと同じ半径で、輪の中は全員同じ威力。
                projectile.ConfigureImpactArea(impactMarkerRadius * size, 1f);
                projectile.SetDestroyOnEnemyHit(true);
                if (impactIceMaterial != null)
                {
                    Material iceMat = impactIceMaterial;
                    float iceRadius = impactMarkerRadius * impactIceRadiusScale * size;
                    int spikes = impactIceSpikeCount;
                    float hold = impactIceHoldSeconds;
                    AudioClip[] rise = impactIceRiseClips;
                    float riseVol = impactIceRiseVolume;
                    AudioClip[] shatter = impactIceShatterClips;
                    float shatterVol = impactIceShatterVolume;
                    // 壁・天井に当たったら、その面から生やす（面の向きは弾が渡す）。
                    projectile.SetImpactCallback((point, normal) =>
                        IceSpikeBurst.Spawn(point, iceRadius, iceMat, spikes, hold, rise, riseVol, shatter, shatterVol, 0f, normal));
                }
            }

            float scale = visualScale * size;
            if (!Mathf.Approximately(scale, 1f))
                projectile.transform.localScale *= scale;

            // 育った弾は重く着弾させる。融合した大槍を細槍と同じ音で落とすと、
            // 5本ぶんが1点に入ったことが耳に返ってこない。溜めた槍も同じ。
            projectile.SetImpactHeaviness(Mathf.Clamp01(impactHeaviness01 + 0.25f * (size - 1f)));
            // 溜めた槍は、着弾で段階に比例した光・揺れ・衝撃の輪を出す（燃え残りは無し）。
            projectile.ConfigureChargePayoff(_payoffLevel, size, new Color(0.55f, 0.85f, 1f), 0f, 0.3f, 0f);

            projectile.Launch(
                owner,
                direction,
                damage,
                projectileSpeed,
                projectileLifetimeSeconds);
            projectile.vaultSpell = VaultSpell.IceSpear;

            // 弧は Launch の後に渡す（速さと始点は Launch の値を使う）。
            ApplyArcFlight(projectile, solution, direction);
        }

        SpawnMuzzleBurst(solution.muzzle, solution.direction);
    }

    /// <summary>
    /// 槍1本ぶんのランダムな弧を決めて弾へ渡す。弧の決め方は杖・ウィザードの氷槍と共通（<see cref="BezierFlightPath"/>）。
    /// 一斉射で扇に開いた槍は、狙点までの距離はそのままに、その槍の向きの先を狙点にする。
    /// </summary>
    void ApplyArcFlight(PlayerSwordQiProjectile projectile, in PlayerProjectileAimSolution solution, Vector3 direction)
    {
        if (!arcFlight || projectile == null)
            return;

        float distance = Vector3.Distance(solution.muzzle, solution.targetPoint);
        Vector3 target = solution.muzzle + direction * distance;

        if (!BezierFlightPath.TryBuildRandomArc(
                solution.muzzle, target, 0f,
                arcBulgeRatioRange, arcMaxBulgeMeters, arcVerticalRatio, arcMinDistanceMeters,
                out Vector3 control1, out Vector3 control2, out Vector3 end))
            return;

        projectile.SetBezierPath(control1, control2, end);
    }

    public bool TryBuildAimPreview(in PlayerAimPreviewContext context, out PlayerSkillAimPreview preview)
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
            impactMarkerRadius);

        return true;
    }

    // 長押しの溜め（holdToChargeStacks）で魔法陣の前に浮かべる実物。実弾と同じプレハブ・大きさ・撃つ位置。
    public GameObject ChargeVisualPrefab => projectilePrefab != null ? projectilePrefab.gameObject : null;
    public float ChargeVisualBaseScale => visualScale;
    public float ChargeVisualStartFraction => 1f;
    public float ChargeVisualOutwardPerScale => 0.12f;
    public int ChargeVisualCount => Mathf.Max(1, volleyCount);
    public bool ChargeVisualConverge => false;

    public bool TryResolveChargeVisualPose(in PlayerAimPreviewContext context, out Vector3 muzzle, out Vector3 direction)
    {
        if (TrySolveAim(in context, out PlayerProjectileAimSolution solution))
        {
            muzzle = solution.muzzle;
            direction = solution.direction;
            return true;
        }
        muzzle = default;
        direction = default;
        return false;
    }

    bool TrySolveAim(in PlayerAimPreviewContext context, out PlayerProjectileAimSolution solution) =>
        PlayerProjectileAim.TrySolve(
            context.aimCamera,
            context.casterTransform,
            context.launchAnchor,
            aim,
            context.ResolveFallbackDirection(),
            out solution);

    /// <summary>
    /// 弾が実際に止まる点。<b>壁か、線上で最初の敵の体</b>のどちらか近いほう。
    /// 弾は最初の敵で砕けるので、敵を数えないと、敵に重ねて撃ったのに予兆の輪だけが敵の後ろに出る
    /// （<see cref="PlayerAimUtility.ResolveStraightImpactPoint"/>）。壺は数えない（弾は壺では止まらず、壊しながら進む）。
    /// </summary>
    Vector3 ResolveImpactPoint(in PlayerAimPreviewContext context, in PlayerProjectileAimSolution solution)
    {
        Transform ownerRoot = context.casterTransform != null ? context.casterTransform.root : null;
        return PlayerAimUtility.ResolveStraightImpactPoint(
            solution.muzzle, solution.direction, MaxRange, 0.18f, ownerRoot, stopsAtEnemy: true);
    }

    static Material s_muzzleBurstMaterial;

    /// <summary>
    /// 発射の氷片の材質。<b>1 つを使い回す</b>。発射のたびに new Material すると、
    /// 連射（ガトリング）で毎秒十数個の材質が残り続ける（Destroy しない限り消えない）。
    /// </summary>
    static Material MuzzleBurstMaterial()
    {
        if (s_muzzleBurstMaterial != null)
            return s_muzzleBurstMaterial;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Particles/Standard Unlit")
            ?? Shader.Find("Sprites/Default");
        s_muzzleBurstMaterial = new Material(shader) { name = "IceSpearMuzzleBurst (runtime)" };
        // 丸い光の絵と加算を設定する。無いと、引き伸ばし描画で不透明の細長い四角になる。
        VfxSoftParticle.Configure(s_muzzleBurstMaterial);
        return s_muzzleBurstMaterial;
    }

    /// <summary>
    /// 銃口に残す氷片。弾を追わず<b>その場に散る</b>のが要点 ――
    /// 弾と一緒に飛ばすと、速すぎて画面から消えるだけで何も残らない。
    /// </summary>
    void SpawnMuzzleBurst(Vector3 muzzle, Vector3 direction)
    {
        if (muzzleBurstCount <= 0)
            return;

        var host = new GameObject("IceSpearMuzzleBurst");
        host.transform.SetPositionAndRotation(muzzle, Quaternion.LookRotation(direction, Vector3.up));

        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            muzzleBurstLifetimeSeconds * 0.55f, muzzleBurstLifetimeSeconds);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 7.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.11f);
        main.startColor = new ParticleSystem.MinMaxGradient(muzzleBurstColor);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, muzzleBurstCount * 2);
        main.gravityModifier = 0.35f;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)muzzleBurstCount) });

        // 前方へ抜ける円錐。真横に散らすと「撃った向き」が読めない。
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 34f;
        shape.radius = 0.08f;

        ParticleSystem.ColorOverLifetimeModule fade = ps.colorOverLifetime;
        fade.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(muzzleBurstColor, 0f),
                new GradientColorKey(Color.white, 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0f, 1f),
            });
        fade.color = gradient;

        var renderer = host.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.05f;
        renderer.lengthScale = 2.4f;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        renderer.sharedMaterial = MuzzleBurstMaterial();

        ps.Play(true);
        Destroy(host, muzzleBurstLifetimeSeconds + 0.4f);
    }
}
