using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 光線（レーザー）を撃つスキル効果。見張りの眼光弾を奪うと手に入る。
///
/// <b>弾ではなく即着の線。</b>撃った瞬間に銃口から壁まで一直線に届き、
/// 途中の敵を全部貫く。狙いの予兆（線）と実際の判定は同じ式を通すので必ず一致する。
///
/// <b>一撃。</b><see cref="SkillBaneTarget"/> の baneKey がこの効果の baneKey と同じ敵は、
/// 残り HP ぶんを防御無視で入れて倒す（見張り）。それ以外の敵には普通のスキルダメージ。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_LaserBeam", menuName = "Combat/Skill Effects/Fire Laser Beam")]
public class FireLaserBeamSkillEffect : PlayerSkillEffect, IPlayerSkillAimPreviewSource, IScrollSpell
{
    [Header("光線")]
    [Tooltip("届く最大距離（m）。")]
    [SerializeField, Min(1f)] float maxRange = 45f;
    [Tooltip("当たり判定の太さ（半径 m）。見た目の光より少し太くしておくと『かすったのに当たらない』が減る。")]
    [SerializeField, Min(0.02f)] float hitRadius = 0.45f;
    [Tooltip("ON: 途中の敵を全部貫く。OFF: 最初の敵で止まる。")]
    [SerializeField] bool pierceEnemies = true;
    [Tooltip("壁の手前で止める判定の太さ。細くしておかないと、壁際の敵に届く前に止まる。")]
    [SerializeField, Min(0.01f)] float environmentHitRadius = 0.12f;

    [Header("狙い")]
    [SerializeField] PlayerProjectileAimSettings aim = new()
    {
        muzzleMode = PlayerSkillMuzzleMode.Auto,
        aimMaxDistance = 90f,
        minAimDistance = 2.5f,
        maxPitchDegrees = 82f,
    };

    [Header("ダメージ")]
    [SerializeField] bool useResolvedSkillDamage = true;
    [SerializeField, Min(0.05f)] float overrideDamage = 48f;

    [Header("一撃")]
    [Tooltip("SkillBaneTarget の baneKey がこれと同じ敵は一撃で倒れる。空なら一撃は無し。")]
    [SerializeField] string baneKey = "WatcherLaser";
    [Tooltip("一撃で倒したときのヒットストップ（秒・実時間）。")]
    [SerializeField, Min(0f)] float baneKillHitStopSeconds = 0.16f;
    [SerializeField, Min(0f)] float baneKillCameraShake = 0.32f;
    [Tooltip("一撃のヒットストップ中の時間の速さ。0 に近いほど『止まる』。")]
    [SerializeField, Range(0f, 0.3f)] float baneKillHitStopTimeScale = 0.02f;
    [Tooltip("一撃で倒した場所に出す閃光の大きさ。")]
    [SerializeField, Min(0f)] float baneKillBurstSize = 4.5f;

    [Header("見た目")]
    [SerializeField] LaserBeamVisual.Settings visual = new();

    /// <summary>見た目の設定。敵の照準線→ビーム（WizardFireBoltAttack）が同じ見た目を使うために公開する。</summary>
    public LaserBeamVisual.Settings VisualSettings => visual;

    [Header("音")]
    [Tooltip("撃った瞬間の音。スキル定義の castSfx と二重に鳴らさないよう、どちらか片方に入れる。")]
    [SerializeField] AudioClip fireClip;
    [SerializeField, Range(0f, 1f)] float fireVolume = 0.9f;
    [Tooltip("当たった所で鳴らす音。")]
    [SerializeField] AudioClip impactClip;
    [SerializeField, Range(0f, 1f)] float impactVolume = 0.8f;
    [Tooltip("一撃で倒したときに重ねて鳴らす音。")]
    [SerializeField] AudioClip baneKillClip;
    [SerializeField, Range(0f, 1f)] float baneKillVolume = 1f;

    [Header("手応え")]
    [Tooltip("外れても撃った瞬間に一瞬止める。溜めを解き放った重さが出る。")]
    [SerializeField, Min(0f)] float fireHitStopSeconds = 0.03f;
    [SerializeField, Min(0f)] float fireCameraShake = 0.1f;
    [Tooltip("敵に当たったときのヒットストップ。")]
    [SerializeField, Min(0f)] float enemyHitStopSeconds = 0.07f;
    [SerializeField, Min(0f)] float enemyHitCameraShake = 0.16f;

    [Header("照射（押している間ずっと・2026-10-28）")]
    [Tooltip("ON: 押している間ずっと光線を出す（ウォッチャーの照射と同じ作り）。OFF: 撃った瞬間に一撃（以前）。")]
    [SerializeField] bool sustainBeam = true;
    [Tooltip("短く押しても最低これだけは出す（秒）。")]
    [SerializeField, Min(0f)] float sustainMinSeconds = 0.5f;
    [Tooltip("押し続けても、これより長くは出さない（秒）。")]
    [SerializeField, Min(0.2f)] float sustainMaxSeconds = 6f;
    [Tooltip("撃った時点で払った最初の 1 単位で、ただで出せる秒数。")]
    [SerializeField, Min(0f)] float sustainFreeSeconds = 1f;
    [Tooltip("そのあと 1 単位の魔力で出せる秒数。払えなくなったら止まる。")]
    [SerializeField, Min(0.1f)] float sustainSecondsPerUnit = 1f;
    [Tooltip("魔力をまとめて払う量（これだけ溜まったら払う）。")]
    [SerializeField, Min(0.5f)] float sustainManaChunk = 5f;
    [Tooltip("当たっている敵へのダメージ間隔（秒）。")]
    [SerializeField, Min(0.05f)] float sustainTickSeconds = 0.2f;
    [Tooltip("1 回のダメージ（スキルの威力に対する割合）。0.2 × 5 回/秒 ＝ 1 秒で一撃ぶん。")]
    [SerializeField, Min(0f)] float sustainDamagePerTickRatio = 0.2f;
    [Tooltip("魔法壁を 1 削る間隔（秒）。ウォッチャーと同じ 0.12。")]
    [SerializeField, Min(0.02f)] float sustainWallChipSeconds = 0.12f;
    [Tooltip("照射中に照準を追う速さ（度/秒）。速くするほど振り回せる。0 で即座。")]
    [SerializeField, Min(0f)] float sustainTurnDegreesPerSecond = 120f;
    [Tooltip("当たった所に出す爆発の間隔（秒）と大きさ。")]
    [SerializeField, Min(0.05f)] float sustainImpactVfxSeconds = 0.22f;
    [SerializeField, Min(0.05f)] float sustainImpactVfxScale = 0.6f;
    [Tooltip("敵に当たった所の閃光の大きさ。")]
    [SerializeField, Min(0.05f)] float sustainBodyImpactScale = 1.08f;
    [Tooltip("敵に当たっている間の揺れ（ダメージごと）。")]
    [SerializeField, Min(0f)] float sustainEnemyHitShake = 0.05f;
    [Tooltip("壁・床に当たった所の爆発（ウォッチャーと同じ VFX_LaserImpact_Surface）。")]
    [SerializeField] GameObject impactSurfacePrefab;
    [Tooltip("敵の体に当たった所の閃光（ウォッチャーと同じ VFX_LaserImpact_Body）。")]
    [SerializeField] GameObject impactBodyPrefab;
    [Tooltip("照射中に鳴らし続ける音（ウォッチャーと同じ）。")]
    [SerializeField] AudioClip sustainLoopClip;
    [SerializeField, Range(0f, 1f)] float sustainLoopVolume = 0.6f;
    [Tooltip("照射中の構え（上半身だけ）。")]
    [SerializeField] AnimationClip sustainStanceClip;
    [Tooltip("スクロールから撃ったときの照射秒数（押しっぱなしが無いので固定）。")]
    [SerializeField, Min(0.2f)] float scrollSustainSeconds = 1.5f;

    public float MaxRange => maxRange;
    public float HitRadius => hitRadius;
    public AudioClip FireClip => fireClip;
    public float FireVolume => fireVolume;
    public AudioClip ImpactClip => impactClip;
    public float ImpactVolume => impactVolume;
    public float FireHitStopSeconds => fireHitStopSeconds;
    public float FireCameraShake => fireCameraShake;
    public float SustainMinSeconds => sustainMinSeconds;
    public float SustainMaxSeconds => sustainMaxSeconds;
    public float SustainFreeSeconds => sustainFreeSeconds;
    public float SustainSecondsPerUnit => sustainSecondsPerUnit;
    public float SustainManaChunk => sustainManaChunk;
    public float SustainTickSeconds => sustainTickSeconds;
    public float SustainDamagePerTickRatio => sustainDamagePerTickRatio;
    public float SustainWallChipSeconds => sustainWallChipSeconds;
    public float SustainTurnDegreesPerSecond => sustainTurnDegreesPerSecond;
    public float SustainImpactVfxSeconds => sustainImpactVfxSeconds;
    public float SustainImpactVfxScale => sustainImpactVfxScale;
    public float SustainBodyImpactScale => sustainBodyImpactScale;
    public float SustainEnemyHitShake => sustainEnemyHitShake;
    public GameObject ImpactSurfacePrefab => impactSurfacePrefab;
    public GameObject ImpactBodyPrefab => impactBodyPrefab;
    public AudioClip SustainLoopClip => sustainLoopClip;
    public float SustainLoopVolume => sustainLoopVolume;
    public AnimationClip SustainStanceClip => sustainStanceClip;
    public float ScrollSustainSeconds => scrollSustainSeconds;

    /// <summary>照射中、毎フレーム手元と狙いの向きを解き直す。</summary>
    public bool TrySolveSustainAim(Camera aimCamera, Transform caster, Transform launchAnchor, out Vector3 muzzle, out Vector3 direction)
    {
        muzzle = default;
        direction = default;
        if (caster == null)
            return false;
        Vector3 fallback = caster.forward;
        fallback.y = 0f;
        if (fallback.sqrMagnitude < 1e-6f)
            fallback = Vector3.forward;
        if (!PlayerProjectileAim.TrySolve(aimCamera, caster, launchAnchor, aim, fallback.normalized, out PlayerProjectileAimSolution s))
            return false;
        muzzle = s.muzzle;
        direction = s.direction.sqrMagnitude > 1e-6f ? s.direction.normalized : fallback.normalized;
        return true;
    }

    static readonly RaycastHit[] s_hits = new RaycastHit[64];
    static readonly List<RaycastHit> s_sorted = new(64);
    static readonly HashSet<int> s_damaged = new();

    public override void Execute(in PlayerSkillEffectContext context)
    {
        PlayerAimPreviewContext aimContext = context.ToAimPreviewContext();
        if (!TrySolveAim(in aimContext, out PlayerProjectileAimSolution solution))
            return;

        float resolvedDamage = useResolvedSkillDamage ? context.resolvedDamage : Mathf.Max(0.05f, overrideDamage);
        if (sustainBeam)
        {
            PlayerSustainedLaserBeam.BeginFromSkill(this, in context, solution.muzzle, solution.direction, resolvedDamage);
            return;
        }
        FireBeam(
            solution.muzzle,
            solution.direction,
            context.casterTransform != null ? context.casterTransform.root : null,
            resolvedDamage,
            context.casterTransform);
    }

    /// <summary>スクロールから撃つ（2026-10-12）。魔法陣の中心から、狙った向きへ光線。</summary>
    public bool CastFromScroll(in ScrollSpellCast cast)
    {
        if (cast.direction.sqrMagnitude < 1e-6f)
            return false;

        float damage = useResolvedSkillDamage ? cast.damage : Mathf.Max(0.05f, overrideDamage);
        if (sustainBeam)
        {
            PlayerSustainedLaserBeam.BeginFromScroll(this, cast.owner, cast.origin, cast.direction, damage);
            return true;
        }
        FireBeam(cast.origin, cast.direction, cast.owner != null ? cast.owner.root : null, damage, null);
        return true;
    }

    public float ScrollAreaRadius => 0f;

    /// <summary>
    /// 光線 1 本ぶんの本体（当たり・見た目・音・手応え）。スキルとスクロールの両方がここを通る。
    /// <paramref name="pulseTarget"/> は撃ち手の魔法陣を光らせる相手（スクロールなら null）。
    /// </summary>
    void FireBeam(Vector3 origin, Vector3 dir, Transform ownerRoot, float damage, Transform pulseTarget)
    {
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;

        // 1) 壁まで。
        float length = maxRange;
        bool hitWall = false;
        Vector3 wallNormal = -dir;
        if (CombatLineOfSightUtility.TryGetEnvironmentBlockAlongMove(
                origin, dir * maxRange, environmentHitRadius, ownerRoot, out RaycastHit wall))
        {
            length = Mathf.Max(0.1f, wall.distance);
            hitWall = true;
            wallNormal = wall.normal;
        }

        // 2) 途中の敵。
        float end = length;
        bool hitEnemy = false;
        Vector3 enemyPoint = Vector3.zero;
        bool baneKilled = false;
        Vector3 baneKillPoint = Vector3.zero;

        int count = Physics.SphereCastNonAlloc(origin, hitRadius, dir, s_hits, length,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);

        s_sorted.Clear();
        for (int i = 0; i < count; i++)
            s_sorted.Add(s_hits[i]);
        s_sorted.Sort((a, b) => a.distance.CompareTo(b.distance));

        s_damaged.Clear();
        for (int i = 0; i < s_sorted.Count; i++)
        {
            RaycastHit h = s_sorted[i];
            Collider col = h.collider;
            if (col == null)
                continue;
            if (ownerRoot != null && col.transform.root == ownerRoot)
                continue;
            if (EnemySolidBody.IsBlockingCollider(col))
                continue;

            // 球の始点が既に重なっていると point が 0 で返る。そのときは最寄り点で代用する。
            Vector3 point = h.distance <= 0f && h.point == Vector3.zero
                ? col.ClosestPoint(origin)
                : h.point;

            PotCrusherCore.PotBreakable pot = col.GetComponentInParent<PotCrusherCore.PotBreakable>();
            if (pot != null)
            {
                if (s_damaged.Add(pot.GetInstanceID()))
                    pot.ApplyDamage(damage, point, dir, 1f);
                continue;
            }

            Health health = null;
            if (EnemyHurtVolume.IsWeaponDamageTarget(col))
                health = col.GetComponentInParent<Health>();
            else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(col))
                health = col.GetComponentOrNull<Health>() ?? col.GetComponentInParent<Health>();

            if (health == null || health.IsDead)
                continue;
            if (!s_damaged.Add(health.GetInstanceID()))
                continue;

            var hitContext = DamageHitContext.AtPoint(point, -1, ownerRoot).AsSkillDamage();

            if (SkillBaneTarget.IsBaneFor(health, baneKey))
            {
                // 奪ったものが鍵になる ―― 残り HP ぶんを防御無視で入れて、確実に一撃にする。
                CombatHit.Apply(health, Mathf.Max(1f, health.CurrentHealth) + 1f, in hitContext,
                    HitFeedback.DamageOnly, ignoreDefense: true);
                if (health.IsDead && !baneKilled)
                    baneKillPoint = point;
                baneKilled |= health.IsDead;
            }
            else
            {
                CombatHit.Apply(health, damage, in hitContext, HitFeedback.Melee);
            }

            if (!hitEnemy)
            {
                hitEnemy = true;
                enemyPoint = point;
            }

            if (!pierceEnemies)
            {
                end = Mathf.Max(0.1f, Vector3.Dot(point - origin, dir));
                break;
            }
        }

        Vector3 endPoint = origin + dir * end;
        MagicImpactSignal.ReportSegment(origin, endPoint, hitRadius, ownerRoot);   // 3 層: スイッチの陣が光線で起きる（2026-10-18）

        // 3) 見た目と音。
        bool stoppedOnEnemy = !pierceEnemies && hitEnemy;
        bool impact = hitWall || stoppedOnEnemy;
        Vector3 impactNormal = stoppedOnEnemy ? -dir : wallNormal;
        LaserBeamVisual.Spawn(visual, origin, endPoint, impact, impactNormal,
            hitEnemy ? enemyPoint : (Vector3?)null);

        // 魔方陣（スキル定義に設定があれば）を、撃った瞬間に強く光らせる。
        if (pulseTarget != null)
            MagicCircleController.TryGet(pulseTarget)?.Pulse(1f);

        if (fireClip != null)
            CombatOneShotAudio.PlayAtPoint(fireClip, origin, fireVolume, 0.97f, 1.03f);
        if (impactClip != null && (impact || hitEnemy))
            CombatOneShotAudio.PlayAtPoint(impactClip, hitEnemy ? enemyPoint : endPoint, impactVolume, 0.95f, 1.05f);

        // 手応え。止める時間は『何が起きたか』で段を付ける ―― 外れ < 命中 < 一撃。
        // 光線の見た目は Time.deltaTime で進むので、止まっている間は光線が画面に残り続ける。
        if (baneKilled)
        {
            if (baneKillHitStopSeconds > 0f)
                GameplayHitStop.Play(baneKillHitStopSeconds, baneKillHitStopTimeScale);
            if (baneKillCameraShake > 0f)
                GameplayCameraShake.Impulse(baneKillCameraShake, 0.35f, 22f, 1.4f);
            if (baneKillClip != null)
                CombatOneShotAudio.PlayAtPoint(baneKillClip, baneKillPoint, baneKillVolume, 0.98f, 1.02f);
            LaserMuzzleBurst.Spawn(baneKillPoint, -dir, visual.flareMaterial, visual.beamMaterial,
                visual.coreColor, visual.glowColor, baneKillBurstSize, visual.lightIntensity * 2f, visual.lightRange * 1.5f);
        }
        else if (hitEnemy)
        {
            if (enemyHitStopSeconds > 0f)
                GameplayHitStop.Play(enemyHitStopSeconds);
            if (enemyHitCameraShake > 0f)
                GameplayCameraShake.Impulse(enemyHitCameraShake, 0.2f);
        }
        else
        {
            if (fireHitStopSeconds > 0f)
                GameplayHitStop.Play(fireHitStopSeconds);
            if (fireCameraShake > 0f)
                GameplayCameraShake.Impulse(fireCameraShake, 0.14f);
        }
    }

    public bool TryBuildAimPreview(in PlayerAimPreviewContext context, out PlayerSkillAimPreview preview)
    {
        preview = default;

        if (!TrySolveAim(in context, out PlayerProjectileAimSolution solution))
            return false;

        Transform ownerRoot = context.casterTransform != null ? context.casterTransform.root : null;
        Vector3 dir = solution.direction.normalized;
        // 貫通しない光線は、最初の敵で止まる。予兆もそこで止める（貫通するときは壁まで）。
        Vector3 impact = PlayerAimUtility.ResolveStraightImpactPoint(
            solution.muzzle, dir, maxRange, environmentHitRadius, ownerRoot, stopsAtEnemy: !pierceEnemies);

        const float PreviewSpeed = 300f;
        float distance = Vector3.Distance(solution.muzzle, impact);
        preview = new PlayerSkillAimPreview(
            PlayerSkillAimPreviewKind.Straight,
            solution.muzzle,
            impact,
            dir * PreviewSpeed,
            0f,
            Mathf.Max(0.02f, distance / PreviewSpeed),
            hitRadius);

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
}
