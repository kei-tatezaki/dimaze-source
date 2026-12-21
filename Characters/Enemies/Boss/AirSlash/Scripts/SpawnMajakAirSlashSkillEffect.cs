using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 奪ったスキル「Magic_Air_Slash」の発射。マジャークが撃つのと<b>同じ見た目</b>の斬撃
/// （地面に半分埋まった巨大な青い刃・両脇の地割れ）を、プレイヤーの向きへ放つ。
///
/// 見た目は <see cref="MajakAirSlashVisual"/> をそのまま使う。敵とプレイヤーで別々に作ると、
/// 片方だけ直されて『奪った技が別物に見える』が起きる。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_MajakMagicAirSlash", menuName = "Combat/Skill Effects/Spawn Majak AirSlash")]
public class SpawnMajakAirSlashSkillEffect : PlayerSkillEffect
{
    [SerializeField] MajakAirSlashLook look;
    [Tooltip("足元から前へどれだけ離して出すか（m）。")]
    [SerializeField] float launchForward = 2.5f;
    [Tooltip("当たり判定の中心の高さ（m）。")]
    [SerializeField] float launchHeight = 1.3f;
    [SerializeField, Min(0.1f)] float projectileSpeed = 18f;
    [SerializeField, Min(0.2f)] float lifetimeSeconds = 1.6f;
    [Tooltip("当たり判定（球）の半径。刃の幅に合わせる。")]
    [SerializeField, Min(0.1f)] float hitRadius = 2.2f;
    [SerializeField, Range(0.1f, 5f)] float damageMultiplier = 1.4f;
    [SerializeField] AudioClip[] castClips;
    [SerializeField, Range(0f, 1f)] float castVolume = 0.9f;
    [SerializeField, Range(0.4f, 1.6f)] float castPitch = 0.85f;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        Transform caster = context.casterTransform;
        if (caster == null)
            return;

        // 地面を這う技なので向きは水平だけ使う
        Vector3 dir = context.fireDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
        {
            dir = caster.forward;
            dir.y = 0f;
        }
        dir.Normalize();

        Vector3 ground = caster.position;
        if (Physics.Raycast(caster.position + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 4f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            ground.y = hit.point.y;

        Vector3 origin = ground + dir * launchForward + Vector3.up * launchHeight;
        var go = new GameObject("PlayerMajakAirSlash");
        go.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(dir, Vector3.up));

        var visualGo = new GameObject("Visual");
        visualGo.transform.SetParent(go.transform, false);
        visualGo.AddComponent<MajakAirSlashVisual>().Init(look, lifetimeSeconds, -launchHeight);

        var projectile = go.AddComponent<MajakPlayerAirSlashProjectile>();
        float penetration = context.unitStats != null ? Mathf.Max(0f, context.unitStats.Penetration) : 0f;
        projectile.Launch(caster, dir, Mathf.Max(1f, context.resolvedDamage * damageMultiplier),
            projectileSpeed, lifetimeSeconds, hitRadius, penetration);

        if (castClips != null && castClips.Length > 0)
        {
            AudioClip clip = castClips[Random.Range(0, castClips.Length)];
            if (clip != null)
                CombatOneShotAudio.PlayAtPoint(clip, caster.position, castVolume, castPitch * 0.97f, castPitch * 1.03f);
        }
    }
}

/// <summary>
/// プレイヤーが撃つ巨大な斬撃の当たり。地面沿いに直進し、<b>通り抜けた敵すべて</b>に 1 回ずつ当たる。
/// 壁に当たったら砕けて消える。
/// </summary>
public sealed class MajakPlayerAirSlashProjectile : MonoBehaviour
{
    static readonly Collider[] s_buffer = new Collider[64];

    Transform _ownerRoot;
    Vector3 _dir;
    float _speed;
    float _expireAt;
    float _radius;
    float _damage;
    float _penetration;
    bool _done;
    readonly HashSet<int> _damaged = new();

    public void Launch(Transform owner, Vector3 dir, float damage, float speed, float lifetime, float radius, float penetration)
    {
        _ownerRoot = owner != null ? owner.root : null;
        _dir = dir;
        _damage = damage;
        _speed = speed;
        _radius = radius;
        _penetration = penetration;
        _expireAt = Time.time + lifetime;
        Sweep(transform.position, transform.position);
    }

    void Update()
    {
        if (_done)
            return;

        if (Time.time >= _expireAt)
        {
            Destroy(gameObject);
            return;
        }

        Vector3 from = transform.position;
        Vector3 to = from + _dir * (_speed * Time.deltaTime);

        // 壁（床は除く）に刃の中心が当たったら砕ける
        if (Physics.SphereCast(from, 0.4f, _dir, out RaycastHit wall, (to - from).magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && wall.normal.y < 0.5f
            && CombatLineOfSightUtility.IsEnvironmentOccluder(wall.collider))
        {
            Sweep(from, wall.point);
            Shatter(wall.point);
            return;
        }

        transform.position = to;
        Sweep(from, to);
    }

    void Sweep(Vector3 from, Vector3 to)
    {
        int n = Physics.OverlapCapsuleNonAlloc(from, to, _radius, s_buffer,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
            TryDamage(s_buffer[i]);
    }

    void TryDamage(Collider other)
    {
        if (other == null)
            return;
        if (_ownerRoot != null && other.transform.root == _ownerRoot)
            return;
        if (EnemySolidBody.IsBlockingCollider(other))
            return;

        // 索敵用の大きな Trigger（alert range 等）で当てない。刃が遠くにあるのに当たってしまう。
        // Trigger は食らい判定（HurtBody）のときだけ受け付ける。
        bool hurtVolume = EnemyHurtVolume.IsWeaponDamageTarget(other);
        if (other.isTrigger && !hurtVolume)
            return;

        Health health = null;
        if (hurtVolume)
            health = other.GetComponentInParent<Health>();
        else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(other))
            health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();

        if (health == null || health.IsDead || health.CompareTag("Player"))
            return;
        if (!_damaged.Add(health.GetInstanceID()))
            return;

        Transform source = _ownerRoot != null ? _ownerRoot : transform;
        var ctx = DamageHitContext.AtPoint(DamageHitContext.ResolveHitPoint(other, source), -1, source)
            .AsSkillDamage().WithPenetration(_penetration);
        CombatHit.Apply(health, _damage, in ctx, HitFeedback.Magic);

        var impact = GetComponentInChildren<ProjectileImpactVfx>(true);
        if (impact != null)
            impact.PlayImpact(ctx.WorldHitPoint ?? health.transform.position, _dir);
    }

    void Shatter(Vector3 point)
    {
        _done = true;
        var impact = GetComponentInChildren<ProjectileImpactVfx>(true);
        if (impact != null)
            impact.PlayImpact(point, _dir);
        Destroy(gameObject);
    }
}
