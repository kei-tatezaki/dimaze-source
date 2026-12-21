using UnityEngine;

/// <summary>
/// 火の弾を撃つスキル効果。
///
/// SpawnSwordQiProjectileSkillEffect との違いは1点だけ:
/// 弾プレハブが未設定でも SwordQiWaveFactory（＝エアースラッシュの斬撃）に
/// 黙ってフォールバックしない。設定漏れは黙って別の技になるより、
/// エラーを出して何も撃たないほうが原因を追いやすい。
///
/// <b>照準は自分で解く。</b>撃ち手から渡された向きは使わない ――
/// 撃ち手は<b>体の原点</b>から向きを解くが、弾は肩や杖先から出る。
/// その差のぶんだけ弾道が下を向き、狙点の手前で地面に刺さっていた。
/// 銃口を決めてから銃口基準で解けば、この誤差は原理的に生まれない。
/// 予兆（<see cref="TryBuildAimPreview"/>）も同じ式を通すので、線と弾は必ず一致する。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_SpawnFireBolt", menuName = "Combat/Skill Effects/Spawn Fire Bolt")]
public class SpawnFireBoltSkillEffect : PlayerSkillEffect, IPlayerSkillAimPreviewSource, IScrollSpell, IPlayerSkillChargeVisualSource
{
    [Header("弾")]
    [Tooltip("ON: 魔法の弾として撃つ。敵の構え（バンジャなど）に斬り落とされる。")]
    [SerializeField] bool cuttableByEnemyGuard = true;
    [SerializeField] PlayerSwordQiProjectile projectilePrefab;
    [Tooltip("弾速（m/s）。魔法の弾は『避けるかどうかを一瞬で決めさせる』速さが要る。"
        + " 18 では歩いて避けられるので、30 以上を基準にする。")]
    [SerializeField, Min(0.1f)] float projectileSpeed = 34f;
    [SerializeField, Min(0.2f)] float projectileLifetimeSeconds = 2.6f;
    [SerializeField, Min(0.1f)] float visualScale = 1f;

    [Tooltip("この弾の育ち具合（0=素撃ち, 1=溜め上限）。着弾音の重さと爆発の大きさに使われる。\n\n"
        + "<b>弾を大きくしたらここも上げること。</b>大きさだけ変えて音が据え置きだと、"
        + "大きさのほうが嘘に聞こえる ―― 『大きい＝痛い』は目より先に耳が受け取る。")]
    [SerializeField, Range(0f, 1f)] float impactHeaviness01;

    [Header("狙い")]
    [Tooltip("銃口の決め方と狙点の解き方。予兆と実弾はここを共有する。")]
    [SerializeField] PlayerProjectileAimSettings aim = new()
    {
        muzzleMode = PlayerSkillMuzzleMode.Auto,
        aimMaxDistance = 90f,
        minAimDistance = 2.5f,
        maxPitchDegrees = 82f,
    };

    [Header("ダメージ")]
    [SerializeField] bool useResolvedSkillDamage = true;
    [SerializeField, Min(0.05f)] float overrideDamage = 18f;

    [Header("予兆")]
    [Tooltip("着弾サークルの半径（m）。")]
    [SerializeField, Min(0.15f)] float impactMarkerRadius = 0.85f;

    /// <summary>弾が届く最大距離。予兆の線もここで打ち切る。</summary>
    float MaxRange => projectileSpeed * projectileLifetimeSeconds;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        if (projectilePrefab == null)
        {
            Debug.LogError(
                $"[SpawnFireBoltSkillEffect] '{name}' に弾プレハブが未設定のため発射を中止しました。" +
                "（斬撃へのフォールバックはしません）", this);
            return;
        }

        PlayerAimPreviewContext aimContext = context.ToAimPreviewContext();
        if (!TrySolveAim(in aimContext, out PlayerProjectileAimSolution solution))
        {
            // 照準が解けない向き（真下・近すぎる等）でも、ストックは使っているので撃つ。
            // 黙って何も出さないと「溜めたのに見た目だけ出て消えた」になる（2026-10-14）。
            Vector3 fallbackDir = context.fireDirection.sqrMagnitude > 1e-6f
                ? context.fireDirection.normalized
                : (context.casterTransform != null ? context.casterTransform.forward : Vector3.forward);
            Vector3 fallbackMuzzle = context.launchAnchor != null ? context.launchAnchor.position
                : (context.casterTransform != null ? context.casterTransform.position + Vector3.up * 1.4f : Vector3.zero);
            Debug.LogWarning($"[SpawnFireBolt] '{name}' 照準が解けなかったので、撃ち手の向きで撃ちます。 dir={fallbackDir}");
            solution = new PlayerProjectileAimSolution(fallbackMuzzle, fallbackMuzzle + fallbackDir * MaxRange, fallbackDir);
        }
        // 溜めで掲げた火球があれば、その位置から撃つ。
        solution = context.ApplyMuzzleOverride(in solution);

        Quaternion aimRotation = PlayerAimUtility.BuildAimRotation(
            solution.direction,
            context.casterTransform != null ? context.casterTransform.forward : Vector3.forward);

        PlayerSwordQiProjectile projectile =
            Instantiate(projectilePrefab, solution.muzzle, aimRotation);
        if (projectile == null)
            return;

        projectile.MarkCuttableByMagicGuard(cuttableByEnemyGuard);

        // 長押しで注ぎ込んだ段階ぶん大きくする（見た目・当たり・着弾の輪）。威力は呼ぶ側で掛け済み。
        float size = context.chargeSizeScale > 0.01f ? context.chargeSizeScale : 1f;
        float scale = visualScale * size;
        if (!Mathf.Approximately(scale, 1f))
            projectile.transform.localScale *= scale;

        float damage = useResolvedSkillDamage
            ? context.resolvedDamage
            : Mathf.Max(0.05f, overrideDamage);

        // 予兆で描いた輪と<b>同じ半径</b>で巻き込むようにする。
        // 輪を見せておいて中に判定が無いのは、予兆が無いより悪い ――
        // プレイヤーはその輪を信じて置きに行く。
        // Launch より先に渡す（Launch はその場で当てにいくことがある）。
        if (impactMarkerRadius > 0.01f)
            projectile.ConfigureImpactArea(impactMarkerRadius * size);

        // 育った弾は重く着弾させる（音のピッチ・音量と爆発の大きさ）。
        float heaviness = Mathf.Clamp01(impactHeaviness01 + 0.25f * (size - 1f));
        projectile.SetImpactHeaviness(heaviness);

        int chargeLevel = Mathf.Max(1, context.chargeLevel);
        projectile.ConfigureChargePayoff(
            chargeLevel, size, payoffColor,
            lingerSeconds > 0f ? Mathf.Min(lingerMaxSeconds, lingerSeconds + lingerSecondsPerLevel * (chargeLevel - 1)) : 0f,
            lingerTickSeconds, lingerTickDamageRatio);
        projectile.SetLingerDome(lingerDomeMaterial);
        projectile.SetLingerAudio(lingerLoopClip, lingerIgniteClip, lingerAudioVolume);

        projectile.Launch(
            context.casterTransform,
            solution.direction,
            damage,
            projectileSpeed,
            projectileLifetimeSeconds);
        projectile.vaultSpell = VaultSpell.Fireball;

        // 撃った瞬間。魔法陣を光らせ、反動を返す（育った火球ほど重く）。
        MagicCircleController.TryGet(context.casterTransform)?.Pulse(1f);
        PlayerCastRecoil.Fire(solution.direction, 0.45f + 0.55f * heaviness);
    }

    /// <summary>
    /// スクロールから撃つ（2026-10-12）。魔法陣の中心から、狙った向きへ火球を 1 発。
    /// 中身（範囲・重さ・バンジャに斬られる）は <see cref="Execute"/> と同じ。撃ち手の魔法陣のパルスと反動は呼ばない。
    /// </summary>
    public bool CastFromScroll(in ScrollSpellCast cast)
    {
        if (projectilePrefab == null || cast.direction.sqrMagnitude < 1e-6f)
            return false;

        Vector3 dir = cast.direction.normalized;
        PlayerSwordQiProjectile projectile =
            Instantiate(projectilePrefab, cast.origin, PlayerAimUtility.BuildAimRotation(dir, dir));
        if (projectile == null)
            return false;

        projectile.MarkCuttableByMagicGuard(cuttableByEnemyGuard);
        if (!Mathf.Approximately(visualScale, 1f))
            projectile.transform.localScale *= visualScale;
        if (impactMarkerRadius > 0.01f)
            projectile.ConfigureImpactArea(impactMarkerRadius);
        projectile.SetImpactHeaviness(impactHeaviness01);

        float damage = useResolvedSkillDamage ? cast.damage : Mathf.Max(0.05f, overrideDamage);
        projectile.Launch(cast.owner, dir, damage, projectileSpeed, projectileLifetimeSeconds);
        projectile.vaultSpell = VaultSpell.Fireball;
        return true;
    }

    /// <summary>範囲魔法ではない（着弾の輪はあるが、魔法陣を地面で広げる対象ではない）。</summary>
    public float ScrollAreaRadius => 0f;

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

    [Header("着弾後に残って燃え続ける（2026-10-14）")]
    [Tooltip("着弾した場所に残って爆発し続ける秒数（段階 1）。0 で残らない。")]
    [SerializeField, Min(0f)] float lingerSeconds = 0.9f;
    [Tooltip("段階が 1 つ上がるごとに足す秒数（上限なし）。")]
    [SerializeField, Min(0f)] float lingerSecondsPerLevel = 0.5f;
    [Tooltip("残る秒数の上限（どれだけ溜めてもこれより長くは残らない）。")]
    [SerializeField, Min(0.1f)] float lingerMaxSeconds = 2.5f;
    [Tooltip("範囲ダメージの間隔（秒）。")]
    [SerializeField, Min(0.08f)] float lingerTickSeconds = 0.3f;
    [Tooltip("1 回の範囲ダメージ（直撃の威力に対する割合）。")]
    [SerializeField, Min(0f)] float lingerTickDamageRatio = 0.12f;
    [Tooltip("着弾の光・衝撃の輪・閃光の色。")]
    [SerializeField] Color payoffColor = new Color(1f, 0.55f, 0.18f);
    [Tooltip("残る爆発を炎のドームにする材質（M_FireDome）。空なら小さな爆発だけが残る。")]
    [SerializeField] Material lingerDomeMaterial;
    [Tooltip("残る炎が燃え続ける間のループ音（SFX_FireDome_Loop）。")]
    [SerializeField] AudioClip lingerLoopClip;
    [Tooltip("残る炎が膨らむ瞬間の音（SFX_FireDome_Ignite）。")]
    [SerializeField] AudioClip lingerIgniteClip;
    [SerializeField, Range(0f, 1f)] float lingerAudioVolume = 0.8f;

    [Tooltip("長押しの溜めで手元に浮かべる火球の大きさ（実弾の何倍か）。火球は飛んでいる姿が大きいので、手元では小さく持たせる。")]
    [SerializeField, Min(0.05f)] float chargeVisualScale = 0.35f;

    // 長押しの溜め（holdToChargeStacks）で魔法陣の前に浮かべる実物。実弾と同じプレハブ・大きさ・撃つ位置。
    public GameObject ChargeVisualPrefab => projectilePrefab != null ? projectilePrefab.gameObject : null;
    public float ChargeVisualBaseScale => visualScale;
    // 段階 1 では実弾の chargeVisualScale 倍（手のひらの小さな火球）、上限で実弾と同じ大きさ（頭上の大火球）。
    public float ChargeVisualStartFraction => chargeVisualScale;
    public float ChargeVisualOutwardPerScale => 0.32f;
    public int ChargeVisualCount => 1;
    public bool ChargeVisualConverge => true;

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
}
