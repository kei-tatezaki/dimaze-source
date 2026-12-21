using UnityEngine;

/// <summary>
/// 奪ったヘドロを投げる効果。
///
/// <b>狙点はカーソルが指している場所そのもの。</b>
/// 山なりの弾を「向き」で撃たせてはいけない ―― プレイヤーは仰角を暗算できないので、
/// 向きで撃たせると毎回どこへ落ちるか分からないまま投げることになる。
/// カーソルが乗っている床（または敵）を狙点として渡し、
/// <b>そこへ必ず落ちる初速を解く</b>ことで、「見ている所へ落ちる」が保証される。
///
/// 敵側（<see cref="AngryMushroomSludgeShotAttack"/>）が滞空時間から初速を解くのと同じ理屈。
/// 距離が変わっても落ちるまでの秒数が変わらないので、投げる側も間合いを覚え直さずに済む。
///
/// <b>投げ出す位置は銃口（肩／杖先）。</b>以前は体の原点＋オフセットだったが、
/// それだと狙点を解いた基点と実際の出発点が違うので、放物線が僅かにズレていた。
/// 予兆（<see cref="TryBuildAimPreview"/>）は<b>弾と同じ式で解いた放物線</b>を描く。
/// </summary>
[CreateAssetMenu(
    fileName = "SkillEffect_SpawnSludgeGlob",
    menuName = "Combat/Skill Effects/Spawn Sludge Glob")]
public class SpawnSludgeGlobSkillEffect : PlayerSkillEffect, IPlayerSkillAimPreviewSource
{
    const float FallbackArcGravity = 20f;

    [Header("弾")]
    [Tooltip("未設定なら手続き生成の塊を使うので、空のままでも動く。")]
    [SerializeField] PlayerSludgeGlobProjectile projectilePrefab;

    [Tooltip("狙点へ落ちるまでの秒数。<b>短いほど平たく速く飛ぶ。</b>\n"
        + "0.8 だと大きく放り上げるので避けやすい。0.5 前後で『投げつける』速さになる。")]
    [SerializeField, Range(0.2f, 3f)] float flightSeconds = 0.5f;

    [Header("狙い")]
    [Tooltip("銃口の決め方と狙点の解き方。予兆と実弾はここを共有する。")]
    [SerializeField] PlayerProjectileAimSettings aim = new()
    {
        muzzleMode = PlayerSkillMuzzleMode.Auto,
        aimMaxDistance = 40f,
        minAimDistance = 3f,
        maxPitchDegrees = 82f,
    };

    [Header("ダメージ")]
    [SerializeField] bool useResolvedSkillDamage = true;
    [SerializeField, Min(0.05f)] float overrideDamage = 14f;

    [Header("予兆")]
    [Tooltip("着弾サークルの半径（m）。着弾点に集まった敵を巻き込む技なので、"
        + "直進弾より少し大きめにしておくと嘘にならない。")]
    [SerializeField, Min(0.15f)] float impactMarkerRadius = 1.1f;

    [Header("音")]
    [Tooltip("着弾音。敵のヘドロと同じ物を入れておくこと ――"
        + "奪って投げ返す技なので、音が違うと別の技に聞こえる。")]
    [SerializeField] AudioClip[] impactClips = System.Array.Empty<AudioClip>();

    [SerializeField, Range(0f, 1f)] float impactVolume = 0.8f;

    [Tooltip("着弾音の下に敷く2枚目（濡れた層）。敵側と同じ物を入れること。")]
    [SerializeField] AudioClip[] impactLayerClips = System.Array.Empty<AudioClip>();

    [SerializeField, Range(0f, 1f)] float impactLayerVolume = 0.45f;

    float ArcGravity =>
        projectilePrefab != null ? projectilePrefab.ArcGravity : FallbackArcGravity;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        PlayerAimPreviewContext aimContext = context.ToAimPreviewContext();
        if (!TrySolveAim(in aimContext, out PlayerProjectileAimSolution solution))
            return;

        Quaternion aimRotation = PlayerAimUtility.BuildAimRotation(
            solution.direction,
            context.casterTransform != null ? context.casterTransform.forward : Vector3.forward);

        PlayerSludgeGlobProjectile projectile = projectilePrefab != null
            ? Instantiate(projectilePrefab, solution.muzzle, aimRotation)
            : CreateFallbackProjectile(solution.muzzle, aimRotation);

        if (projectile == null)
            return;

        float damage = useResolvedSkillDamage
            ? context.resolvedDamage
            : Mathf.Max(0.05f, overrideDamage);

        projectile.ConfigureImpactAudio(impactClips, impactVolume, impactLayerClips, impactLayerVolume);
        projectile.LaunchBallistic(context.casterTransform, solution.targetPoint, damage, flightSeconds);
    }

    public bool TryBuildAimPreview(in PlayerAimPreviewContext context, out PlayerSkillAimPreview preview)
    {
        preview = default;

        if (!TrySolveAim(in context, out PlayerProjectileAimSolution solution))
            return false;

        // 弾（LaunchBallistic）が解くのと<b>同じ式</b>。ここを別に書くと、
        // 滞空時間や重力を変えた日に予兆だけ古い放物線を描き続ける。
        float t = Mathf.Max(0.05f, flightSeconds);
        Vector3 delta = solution.targetPoint - solution.muzzle;
        Vector3 launchVelocity = delta / t + 0.5f * ArcGravity * t * Vector3.up;

        preview = new PlayerSkillAimPreview(
            PlayerSkillAimPreviewKind.Ballistic,
            solution.muzzle,
            solution.targetPoint,
            launchVelocity,
            ArcGravity,
            t,
            impactMarkerRadius);

        return true;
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
    /// プレハブ未設定でも投げられるようにする逃げ道。
    /// 弾側が見た目を手続き生成できるので、空の GameObject に載せるだけでよい。
    /// </summary>
    static PlayerSludgeGlobProjectile CreateFallbackProjectile(Vector3 position, Quaternion rotation)
    {
        var go = new GameObject("PlayerSludgeGlob");
        go.transform.SetPositionAndRotation(position, rotation);
        return go.AddComponent<PlayerSludgeGlobProjectile>();
    }
}
