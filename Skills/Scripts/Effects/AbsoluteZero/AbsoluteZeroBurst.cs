using System.Collections;
using System.Collections.Generic;
using AbsoluteZeroFx;
using UnityEngine;

/// <summary>
/// 絶対零度 1 回ぶんの演出と判定を走らせる使い捨ての物（2026-10-07）。撃ち手が消えても最後まで動くように独立させてある。
/// 流れは試作の「② インパクト」以降と同じ。
/// </summary>
public sealed class AbsoluteZeroBurst : MonoBehaviour
{
    AbsoluteZeroSettings _s;
    Transform _owner;
    float _damage;
    readonly HashSet<int> _hit = new();

    /// <summary>真下の床の点。床が見つからなければそのまま。</summary>
    public static Vector3 SnapToGround(Vector3 p)
    {
        if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return hit.point;
        return p;
    }

    public static AbsoluteZeroBurst Begin(AbsoluteZeroSettings settings, Vector3 groundCenter, Transform owner, float damage)
    {
        if (settings == null)
            return null;

        var go = new GameObject("AbsoluteZeroBurst");
        go.transform.position = groundCenter;
        var burst = go.AddComponent<AbsoluteZeroBurst>();
        burst._s = settings;
        burst._owner = owner;
        burst._damage = damage;
        burst.StartCoroutine(burst.Run(groundCenter));
        return burst;
    }

    IEnumerator Run(Vector3 g)
    {
        AbsoluteZeroSettings s = _s;
        float reach = s.radius / s.waveSpeed;
        Vector3 c = g + Vector3.up * 0.05f;

        // 床が凍って広がる・亀裂・霜の筋・空気の渦・冷気
        if (s.groundDecalMaterial != null)
            FrozenGround.Spawn(g, s.groundDecalMaterial, s.radius * 1.05f, reach, s.iceHoldSeconds, s.groundFadeSeconds);
        if (s.crackCount > 0)
            IceCrack.Spawn(g, s.radius, s.crackCount, s.waveSpeed, s.iceHoldSeconds, s.groundFadeSeconds);
        if (s.streakCount > 0)
            FrostFX.Streaks(c, s.streakCount);
        if (s.swirlCount > 0)
            AirSwirl.Spawn(g, s.radius * 0.95f, s.swirlCount, s.swirlSeconds, s.swirlWidth, s.swirlAlpha, new Color(0.8f, 0.95f, 1f));
        if (s.mistMaterial != null)
        {
            FrostFX.MistWave(g, s.mistMaterial, s.radius, s.waveSpeed);
            FrostFX.LingeringMist(g, s.mistMaterial, s.radius, reach + s.iceHoldSeconds);
        }

        // 敵: 波が届いた瞬間にダメージ → 凍結（先に凍らせると、ダメージで氷が割れて解けてしまう）
        Collider[] hits = Physics.OverlapSphere(g, s.radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hits.Length; i++)
        {
            Health health = ResolveEnemyHealth(hits[i]);
            if (health == null || !_hit.Add(health.GetInstanceID()))
                continue;

            Vector3 d = health.transform.position - g;
            d.y = 0f;
            if (d.magnitude > s.radius)
                continue;
            StartCoroutine(HitLater(health, d.magnitude / s.waveSpeed, g));
        }

        // 地面の氷柱: 内側に小さな塊、外周に大きな塊。前線に合わせて外へ順に生える
        for (int i = 0; i < s.innerBursts; i++)
        {
            Vector2 rnd = Random.insideUnitCircle;
            float dist = Mathf.Lerp(2f, s.radius * 0.7f, rnd.magnitude);
            Vector3 dir = new(rnd.x, 0f, rnd.y);
            if (dir.sqrMagnitude < 0.0001f)
                dir = Vector3.forward;
            StartCoroutine(BurstLater(g + dir.normalized * dist, dir.normalized, s.innerBurstRadius, s.innerBurstSpikes, dist / s.waveSpeed, 0.35f, 0));
        }

        for (int i = 0; i < s.ringBursts; i++)
        {
            float ang = (float)i / Mathf.Max(1, s.ringBursts) * 360f + Random.Range(-6f, 6f);
            Vector3 dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
            float dist = s.radius * Random.Range(0.85f, 1f);
            float vol = i % 4 == 0 ? 1f : 0.2f;
            StartCoroutine(BurstLater(g + dir * dist, dir, s.ringBurstRadius, s.ringBurstSpikes, dist / s.waveSpeed, vol, s.shardsPerBurst));
        }

        // 全部の氷柱と命中が終わるまで待ってから片付ける
        yield return new WaitForSeconds(reach + 0.5f);
        Destroy(gameObject, 0.1f);
    }

    Health ResolveEnemyHealth(Collider other)
    {
        if (other == null)
            return null;
        if (_owner != null && other.transform.root == _owner.root)
            return null;
        if (EnemySolidBody.IsBlockingCollider(other))
            return null;

        Health health = null;
        if (EnemyHurtVolume.IsWeaponDamageTarget(other))
            health = other.GetComponentInParent<Health>();
        else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(other))
            health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();

        return health != null && !health.IsDead ? health : null;
    }

    IEnumerator HitLater(Health health, float delay, Vector3 center)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);
        if (health == null || health.IsDead)
            yield break;

        if (_damage > 0f)
        {
            var context = DamageHitContext.AtPoint(
                health.transform.position + Vector3.up,
                -1,
                _owner != null ? _owner : transform).AsSkillDamage();
            CombatHit.Apply(health, _damage, in context, HitFeedback.DamageOnly);
        }

        if (!health.IsDead && _s.chillStacks > 0)
            FrostStatus.ApplyChill(health.gameObject, _s.chillStacks, _s.freezeSecondsScale);
    }

    IEnumerator BurstLater(Vector3 p, Vector3 outward, float r, int spikes, float delay, float volScale, int shards)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        AbsoluteZeroSettings s = _s;
        IceSpikeBurst.Spawn(p, r, s.iceMaterial, spikes, s.iceHoldSeconds,
            s.riseClips, s.riseVolume * volScale, s.shatterClips, s.shatterVolume * volScale, 0f, Vector3.up);

        // 氷の塊が外へ弾け飛ぶ（固体感）。当たり判定は他の物に引っかからないよう層を分けない代わりに、すぐ消す
        for (int i = 0; i < shards; i++)
        {
            GameObject chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chunk.name = "IceChunk";
            chunk.transform.position = p + Vector3.up * 0.3f + Random.insideUnitSphere * 0.4f;
            chunk.transform.rotation = Random.rotation;
            chunk.transform.localScale = new Vector3(Random.Range(0.1f, 0.25f), Random.Range(0.12f, 0.3f), Random.Range(0.1f, 0.25f));
            if (s.iceMaterial != null)
                chunk.GetComponent<Renderer>().sharedMaterial = s.iceMaterial;
            var rb = chunk.AddComponent<Rigidbody>();
            rb.AddForce(outward * Random.Range(2f, 5f) + Vector3.up * Random.Range(3f, 6f), ForceMode.VelocityChange);
            rb.AddTorque(Random.insideUnitSphere * 12f, ForceMode.VelocityChange);
            Destroy(chunk, Random.Range(1.2f, 1.8f));
        }
    }
}
