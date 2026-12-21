using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 炎の突進が通った跡の燃える床（2026-10-22 本人「通った跡がしばらく燃える」）。<see cref="ElementRushFx"/> が 0.7m ごとに置く。
/// 2026-11-06 から: 地上にいる者を誰でも 0.5 秒ごとに焼く（炎の属性付き。属性の鎧にも効く）。炎タイプの体・浮いている体は焼けない（<see cref="ElementTypeRules"/>）。
/// 前は「敵の技なら踏んだプレイヤーを、プレイヤーの技なら踏んだ敵を」だった。
/// 同じ相手は帯を何枚踏んでいても 0.5 秒に 1 回だけ焼く。
/// </summary>
public sealed class ElementRushTrail : MonoBehaviour
{
    const float TickSeconds = 0.5f;
    const float OwnerGraceSeconds = 0.6f;
    static readonly Dictionary<int, float> s_nextHit = new Dictionary<int, float>();
    static readonly Collider[] s_overlap = new Collider[24];
    static readonly HashSet<Health> s_seen = new HashSet<Health>();

    Transform _owner;
    Health _ownerHealth;
    bool _ownerIsPlayer;
    bool _ownerLeft;
    float _damage, _life, _age, _radius, _nextTick;
    ParticleSystem _flames, _smoke;
    Light _light;

    public static ElementRushTrail Spawn(Vector3 at, Transform owner, bool ownerIsPlayer, float damage, float seconds, float radius)
    {
        ElementCatalog cat = ElementCatalog.Instance;
        var go = new GameObject("FireRushTrail");
        go.transform.position = at;
        var t = go.AddComponent<ElementRushTrail>();
        t._owner = owner;
        t._ownerHealth = owner != null ? owner.GetComponentInParent<Health>() : null;
        t._ownerIsPlayer = ownerIsPlayer;
        t._damage = damage;
        t._life = Mathf.Max(0.5f, seconds);
        t._radius = Mathf.Clamp(radius * 0.9f, 0.5f, 1.4f);
        t._nextTick = Time.time + 0.15f;
        if (cat != null)
        {
            Material flame = cat.armorFlameMaterial != null ? cat.armorFlameMaterial : cat.particleAdditive;
            t._flames = MakeLoop(go.transform, "Flames", flame, 46f, new Vector2(0.45f, 0.75f), new Vector2(0.5f, 0.85f), 1.3f, t._radius,
                new Color(1f, 0.62f, 0.25f), new Color(1f, 0.32f, 0.06f), new Color(0.45f, 0.05f, 0.02f), 0.95f);
            t._smoke = MakeLoop(go.transform, "Smoke", cat.particleAlpha, 4f, new Vector2(1f, 1.6f), new Vector2(0.4f, 0.7f), 0.8f, t._radius,
                new Color(0.25f, 0.2f, 0.18f), new Color(0.2f, 0.18f, 0.16f), new Color(0.35f, 0.33f, 0.32f), 0.3f);
        }
        var lg = new GameObject("Light");
        lg.transform.SetParent(go.transform, false);
        lg.transform.localPosition = Vector3.up * 0.4f;
        t._light = lg.AddComponent<Light>();
        t._light.type = LightType.Point;
        t._light.color = new Color(1f, 0.5f, 0.15f);
        t._light.range = 2.2f;
        t._light.intensity = 0f;
        t._light.shadows = LightShadows.None;
        return t;
    }

    static ParticleSystem MakeLoop(Transform parent, string name, Material mat, float rate, Vector2 life, Vector2 size, float rise, float radius,
        Color a, Color b, Color c, float alpha)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;
        m.playOnAwake = false;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        m.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        m.startSpeed = 0f;
        m.startColor = new Color(1f, 1f, 1f, alpha);
        m.maxParticles = 200;
        var em = ps.emission; em.enabled = true; em.rateOverTime = rate;
        // 床の円の中から出して、真上へ昇らせる（円の形の向きのままだと床を這って見えない）。床から少し浮かせる（炎の材質は面に近いと薄くなる）
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = radius; sh.rotation = new Vector3(90f, 0f, 0f);
        sh.position = new Vector3(0f, 0.18f, 0f);
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.y = new ParticleSystem.MinMaxCurve(rise * 0.6f, rise);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 0.35f), new GradientColorKey(c, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var sz = ps.sizeOverLifetime; sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.4f, 1f), new Keyframe(1f, 0.3f)));
        var n = ps.noise; n.enabled = true; n.strength = 0.35f; n.frequency = 1.4f; n.quality = ParticleSystemNoiseQuality.Low;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();
        return ps;
    }

    void Update()
    {
        _age += Time.deltaTime;
        float burning01 = 1f - Mathf.Clamp01((_age - (_life - 0.8f)) / 0.8f);   // 最後の 0.8 秒で弱まる
        if (_flames != null)
        {
            var em = _flames.emission; em.rateOverTime = 46f * burning01;
        }
        if (_light != null)
            _light.intensity = (1.1f + Mathf.PerlinNoise(Time.time * 8f, transform.position.x) * 0.8f) * burning01 * Mathf.Clamp01(_age * 6f);

        if (_age < _life && Time.time >= _nextTick)
        {
            _nextTick = Time.time + 0.1f;
            Burn();
        }

        if (_age >= _life)
        {
            if (_flames != null) _flames.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (_smoke != null) _smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (_age >= _life + 1.6f)
                Destroy(gameObject);
        }
    }

    void Burn()
    {
        Vector3 c = transform.position + Vector3.up * 0.5f;
        if (!_ownerLeft && _ownerHealth != null)
        {
            Vector3 d = _ownerHealth.transform.position - transform.position; d.y = 0f;
            if (d.magnitude > _radius + 0.6f) _ownerLeft = true;
        }
        int n = Physics.OverlapSphereNonAlloc(c, _radius + 0.3f, s_overlap, ~0, QueryTriggerInteraction.Collide);
        s_seen.Clear();
        for (int i = 0; i < n; i++)
        {
            Collider col = s_overlap[i];
            if (col == null) continue;
            Health h = col.GetComponentInParent<Health>();
            if (h == null || h.IsDead || !s_seen.Add(h)) continue;
            // 置いた本人は、置いた直後だけ焼かない（突進で通り抜ける間に自分の跡で焼けないように）
            if (h == _ownerHealth && _age < OwnerGraceSeconds) continue;
            // 2026-11-14 本人「使っただけなのにダメージを喰らう」: 本人は、一度その炎から出るまで焼かない
            // （突進の止まった所・溜めた火球が足もとの床を擦った所に立ったままで焼けていた）。出た後に踏み直したら焼ける
            if (h == _ownerHealth && !_ownerLeft) continue;
            bool isPlayer = h.transform.root.CompareTag("Player");
            if (!isPlayer && !TrapRefs.IsEnemy(h)) continue; // 仲間・物は焼かない
            // 2026-11-06: 燃える床は地上の誰でも焼く（敵の炎でも敵を、自分の炎でも自分を）。炎タイプと浮いている者だけ焼けない
            if (!ElementTypeRules.GroundFireBurns(h)) continue;
            int key = h.GetInstanceID();
            if (s_nextHit.TryGetValue(key, out float next) && Time.time < next) continue;
            s_nextHit[key] = Time.time + TickSeconds;
            var ctx = DamageHitContext.AtPoint(col.ClosestPoint(c), -1, _owner != null ? _owner : transform).WithElements(ElementMask.Fire);
            if (h.WouldBlockIncomingDamage(in ctx)) continue;
            if (isPlayer)
            {
                // 敵 → プレイヤー: ほかの敵の攻撃と同じ門（吸収の無敵・演出中など）を通す
                var gate = new PlayerDamageHitContext
                {
                    Channel = PlayerDamageChannel.AreaEffect,
                    Target = h,
                    DealerRoot = _owner,
                    Source = this,
                    DamageAmount = _damage,
                    ApplyKnockback = false,
                };
                if (!PlayerDamageReceiveGate.ShouldAcceptDamage(in gate, out _)) continue;
            }
            h.TakeDamage(_damage, in ctx);
        }
        if (s_nextHit.Count > 256) s_nextHit.Clear();
    }
}
