using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 魔力の杭（2026-11-09）。投げるとどこにでも刺さり、スペルイーター（R）で食いつくとプレイヤーを引っ張る。
/// 敵に当たると豆鉄砲（小さなダメージ）で消える。1 回使ったら消える。部屋に最初から刺さっていることもある。
/// <para>本人の言葉: 「魔力付きの杭を投げてそこにスペルイーターを出すと食いついて思いっきりプレイヤーを動かす」</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class MagicStake : MonoBehaviour
{
    static readonly List<MagicStake> s_stuck = new List<MagicStake>();
    public static IReadOnlyList<MagicStake> Stuck => s_stuck;

    public static readonly Color GlowColor = new Color(0.35f, 0.95f, 1f);   // 魔力の水色（紫は異空間の色なので使わない）

    enum State { Flying, Stuck, Consumed }
    State _state;
    Vector3 _velocity;
    float _flightTime;
    Transform _owner;
    Vector3 _normal = Vector3.up;
    Light _light;
    Renderer[] _glowRenderers;
    MaterialPropertyBlock _mpb;
    float _consumeT;
    float _phase;

    /// <summary>刺さっている先（食いつく場所）。回復の結晶は結晶そのもの。</summary>
    public Vector3 BitePoint => (_reusable || _airFrozen) ? transform.position : transform.position - transform.forward * 0.5f;   // 外に出ている結晶のあたり

    bool _airFrozen;
    /// <summary>飛んでいる途中で食いつかれた: その場で止まる（2026-11-10 本人「吸い込んでる間も杭が動き続けて、スペルイーターが後ろに残る」）。</summary>
    public void FreezeInAir()
    {
        if (_state != State.Flying) return;
        _airFrozen = true;
        _velocity = Vector3.zero;
        _normal = Vector3.up;
        _state = State.Stuck;
        var trail = GetComponent<TrailRenderer>();
        if (trail != null) trail.emitting = false;
        if (!s_stuck.Contains(this)) s_stuck.Add(this);
    }

    // ── 回復の結晶（2026-11-10）: 何度でも食いつける。使うと数秒消えて戻る。着くとジャンプが 1 回戻る（引っ張りの着地で共通） ──
    bool _reusable;
    float _respawnSeconds;
    float _respawnAt;
    Transform _anchorVisual;
    /// <summary>回復の結晶か（何度でも使える）。</summary>
    public bool IsReusableAnchor => _reusable;

    /// <summary>空中に浮かぶ回復の結晶を置く。visualPrefab は見た目（光る所は材質の発光で）。</summary>
    public static MagicStake PlaceAnchor(Vector3 position, Transform parent, GameObject visualPrefab, float respawnSeconds = 2.5f)
    {
        var go = new GameObject("MagicStake_Anchor");
        var s = go.AddComponent<MagicStake>();
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.rotation = Quaternion.identity;
        s._reusable = true;
        s._respawnSeconds = Mathf.Max(0.2f, respawnSeconds);
        s.BuildAnchorVisual(visualPrefab);
        s._normal = Vector3.up;
        s._state = State.Stuck;
        s_stuck.Add(s);
        return s;
    }

    void BuildAnchorVisual(GameObject prefab)
    {
        if (prefab != null)
        {
            var v = Instantiate(prefab, transform);
            v.name = "Visual";
            v.transform.localPosition = Vector3.zero;
            v.transform.localRotation = Quaternion.identity;
            foreach (var c in v.GetComponentsInChildren<Collider>()) Destroy(c);
            _anchorVisual = v.transform;
            var list = new List<Renderer>();
            foreach (var r in v.GetComponentsInChildren<Renderer>())
                if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_EMISSION")) list.Add(r);
            _glowRenderers = list.ToArray();
        }
        else
        {
            BuildVisual();
            transform.localScale = Vector3.one * VisualScale;
            _anchorVisual = null;
        }
        _mpb = new MaterialPropertyBlock();
        _phase = Random.value * 10f;
        if (_light == null)
        {
            var lgo = new GameObject("Glow");
            lgo.transform.SetParent(transform, false);
            _light = lgo.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = GlowColor;
            _light.range = 4f;
            _light.intensity = 1.5f;
            _light.shadows = LightShadows.None;
        }
    }
    /// <summary>刺さった面の向き（壁の外向き）。</summary>
    public Vector3 SurfaceNormal => _normal;
    public bool IsAvailable => _state == State.Stuck;
    /// <summary>まだ飛んでいる（投げてすぐ R で食いつける・2026-11-10）。</summary>
    public bool IsFlying => _state == State.Flying;
    static MagicStake s_lastThrown;

    // ------------------------------------------------------------------ 作る

    public static MagicStake Throw(Vector3 from, Vector3 velocity, Transform owner)
    {
        MagicStake s = Build("MagicStake_Flying");
        s.transform.position = from;
        s.transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up);
        s._velocity = velocity;
        s._owner = owner;
        s._state = State.Flying;
        s_lastThrown = s;
        var trail = s.gameObject.AddComponent<TrailRenderer>();
        trail.time = 0.18f;
        trail.startWidth = 0.07f;
        trail.endWidth = 0f;
        trail.material = new Material(Shader.Find("Sprites/Default"));
        trail.startColor = new Color(GlowColor.r, GlowColor.g, GlowColor.b, 0.9f);
        trail.endColor = new Color(GlowColor.r, GlowColor.g, GlowColor.b, 0f);
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return s;
    }

    /// <summary>最初から刺さっている杭を置く（部屋の生成から）。</summary>
    public static MagicStake PlaceStuck(Vector3 point, Vector3 surfaceNormal, Transform parent)
    {
        MagicStake s = Build("MagicStake_Placed");
        if (parent != null)
            s.transform.SetParent(parent, true);
        s.StickAt(point, surfaceNormal, -surfaceNormal, silent: true);
        return s;
    }

    /// <summary>見た目の大きさ（遠くからでも見えるように少し大きめ）。</summary>
    public const float VisualScale = 1.5f;

    static MagicStake Build(string name)
    {
        var go = new GameObject(name);
        var s = go.AddComponent<MagicStake>();
        s.BuildVisual();
        go.transform.localScale = Vector3.one * VisualScale;
        return s;
    }

    // ------------------------------------------------------------------ 狙われている印

    bool _targeted;
    float _targetedAt;

    /// <summary>R で食いつける杭として狙われている間、明るく脈打たせる（MagicStakeGrapple が毎フレーム立てる）。</summary>
    public void SetTargeted(bool on)
    {
        if (on && !_targeted) _targetedAt = Time.time;
        _targeted = on;
    }

    static Material s_shaftMat, s_crystalMat;

    void BuildVisual()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (s_shaftMat == null && lit != null)
        {
            s_shaftMat = new Material(lit) { name = "MagicStake_Shaft" };
            s_shaftMat.SetColor("_BaseColor", new Color(0.16f, 0.14f, 0.13f));
            s_shaftMat.SetFloat("_Smoothness", 0.35f);
            s_shaftMat.SetFloat("_Metallic", 0.4f);
        }
        if (s_crystalMat == null && lit != null)
        {
            s_crystalMat = new Material(lit) { name = "MagicStake_Crystal" };
            s_crystalMat.SetColor("_BaseColor", new Color(0.55f, 0.95f, 1f));
            s_crystalMat.SetFloat("_Smoothness", 0.85f);
            s_crystalMat.EnableKeyword("_EMISSION");
            s_crystalMat.SetColor("_EmissionColor", GlowColor * 2.2f);
        }

        // 先（刺さる側）が +Z。根元に光る結晶、柄に光る筋
        var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(shaft.GetComponent<Collider>());
        shaft.name = "Shaft";
        shaft.transform.SetParent(transform, false);
        shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        shaft.transform.localPosition = new Vector3(0f, 0f, -0.32f);
        shaft.transform.localScale = new Vector3(0.05f, 0.34f, 0.05f);
        shaft.GetComponent<Renderer>().sharedMaterial = s_shaftMat;

        var tip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(tip.GetComponent<Collider>());
        tip.name = "Tip";
        tip.transform.SetParent(transform, false);
        tip.transform.localPosition = new Vector3(0f, 0f, 0.06f);
        tip.transform.localRotation = Quaternion.Euler(0f, 0f, 45f) * Quaternion.Euler(45f, 0f, 0f);
        tip.transform.localScale = new Vector3(0.06f, 0.06f, 0.06f);
        tip.GetComponent<Renderer>().sharedMaterial = s_shaftMat;

        var crystal = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(crystal.GetComponent<Collider>());
        crystal.name = "Crystal";
        crystal.transform.SetParent(transform, false);
        crystal.transform.localPosition = new Vector3(0f, 0f, -0.66f);
        crystal.transform.localScale = new Vector3(0.11f, 0.11f, 0.16f);
        crystal.GetComponent<Renderer>().sharedMaterial = s_crystalMat;

        var band = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(band.GetComponent<Collider>());
        band.name = "Band";
        band.transform.SetParent(transform, false);
        band.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        band.transform.localPosition = new Vector3(0f, 0f, -0.3f);
        band.transform.localScale = new Vector3(0.062f, 0.2f, 0.062f);
        band.GetComponent<Renderer>().sharedMaterial = s_crystalMat;

        foreach (var r in GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _glowRenderers = new[] { crystal.GetComponent<Renderer>(), band.GetComponent<Renderer>() };
        _mpb = new MaterialPropertyBlock();
        _phase = Random.value * 10f;

        var lgo = new GameObject("Glow");
        lgo.transform.SetParent(transform, false);
        lgo.transform.localPosition = new Vector3(0f, 0f, -0.66f);
        _light = lgo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = GlowColor;
        _light.range = 3f;
        _light.intensity = 1.2f;
        _light.shadows = LightShadows.None;
    }

    // ------------------------------------------------------------------ 動き

    void OnDisable() => s_stuck.Remove(this);

    void Update()
    {
        float dt = Time.deltaTime;
        switch (_state)
        {
            case State.Flying: TickFlight(dt); break;
            case State.Stuck: TickGlow(); break;
            case State.Consumed: TickConsume(); break;
        }
    }

    void TickFlight(float dt)
    {
        MagicStakeSettings set = MagicStakeSettings.Get();
        _flightTime += dt;
        if (_flightTime > set.maxFlightSeconds)
        {
            Destroy(gameObject);
            return;
        }
        Vector3 from = transform.position;
        _velocity += Vector3.down * set.throwGravity * dt;
        Vector3 step = _velocity * dt;
        float len = step.magnitude;
        if (len < 1e-5f)
            return;
        Vector3 dir = step / len;

        var hits = Physics.RaycastAll(from, dir, len + 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var h in hits)
        {
            Collider c = h.collider;
            if (c == null || IsOwner(c))
                continue;
            Health hp = ResolveEnemyHealth(c);
            if (hp != null)
            {
                HitEnemy(hp, h.point);
                return;
            }
            if (c.isTrigger)
                continue;   // 判定の箱などは素通り
            StickAt(h.point, h.normal, dir, silent: false);
            // 刺さった部屋に付ける（層が変わって部屋が消えたら杭も一緒に消える）。
            // 壁そのものは伸縮した箱が多く、子にすると形が歪むので、部屋（大きさ 1）に付ける
            var room = c.GetComponentInParent<DungeonGen.DungeonModule>();
            if (room != null)
                transform.SetParent(room.transform, true);
            return;
        }
        transform.position = from + step;
        transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
    }

    bool IsOwner(Collider c)
    {
        Transform r = c.transform.root;
        if (_owner != null && r == _owner.root)
            return true;
        return r.CompareTag("Player");
    }

    static Health ResolveEnemyHealth(Collider c)
    {
        Health h = null;
        if (EnemyHurtVolume.IsWeaponDamageTarget(c))
            h = c.GetComponentInParent<Health>();
        else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(c))
            h = c.GetComponentOrNull<Health>() ?? c.GetComponentInParent<Health>();
        if (h == null || h.IsDead || h.transform.root.CompareTag("Player"))
            return null;
        return h;
    }

    void HitEnemy(Health hp, Vector3 point)
    {
        MagicStakeSettings set = MagicStakeSettings.Get();
        var ctx = DamageHitContext.AtPoint(point, -1, _owner);
        CombatHit.Apply(hp, set.enemyDamage, in ctx, HitFeedback.DamageOnly);
        if (set.enemyHitClip != null)
            CombatOneShotAudio.PlayAtPoint(set.enemyHitClip, point, 0.7f, 0.95f, 1.08f);
        SpawnSpark(point, 0.35f);
        Destroy(gameObject);
    }

    void StickAt(Vector3 point, Vector3 normal, Vector3 flyDir, bool silent)
    {
        _state = State.Stuck;
        _normal = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
        // 少し食い込ませる。向きは飛んできた向きと面の向きの間（真っすぐ刺さりすぎないように）
        Vector3 into = Vector3.Slerp(flyDir.normalized, -_normal, 0.35f).normalized;
        transform.rotation = Quaternion.LookRotation(into, Vector3.up);
        transform.position = point + into * 0.12f;
        var trail = GetComponent<TrailRenderer>();
        if (trail != null) trail.emitting = false;
        s_stuck.Add(this);
        if (!silent)
        {
            MagicStakeSettings set = MagicStakeSettings.Get();
            if (set.stickClip != null)
                CombatOneShotAudio.PlayAtPoint(set.stickClip, point, 0.8f, 0.95f, 1.05f, emitWorldSound: false);
            SpawnSpark(point, 0.25f);
        }
    }

    void TickGlow()
    {
        if (_reusable && _anchorVisual != null)
        {
            _anchorVisual.localPosition = new Vector3(0f, 0.12f * Mathf.Sin(Time.time * 1.6f + _phase), 0f);
            _anchorVisual.localRotation = Quaternion.Euler(0f, Time.time * 40f + _phase * 30f, 0f);
        }
        float k = 0.75f + 0.25f * Mathf.Sin(Time.time * 3.2f + _phase);
        float boost = 1f;
        if (_targeted)
        {
            // 狙われている: 速く強く脈打つ（「今 R で食いつける」）
            k = 0.6f + 0.4f * Mathf.Sin((Time.time - _targetedAt) * 14f);
            boost = 2.4f;
        }
        if (_light != null) { _light.intensity = (0.9f + 0.6f * k) * boost; _light.range = _targeted ? 4.5f : 3f; }
        if (_glowRenderers != null)
        {
            _mpb.SetColor("_EmissionColor", GlowColor * (1.4f + 1.4f * k) * boost);
            foreach (var r in _glowRenderers) if (r != null) r.SetPropertyBlock(_mpb);
        }
    }

    // ------------------------------------------------------------------ 使う

    /// <summary>食いつかれて使い切った。光って縮んで消える。</summary>
    public void Consume()
    {
        if (_state == State.Consumed)
            return;
        _state = State.Consumed;
        s_stuck.Remove(this);
        _consumeT = 0f;
        SpawnSpark(transform.position, 0.45f);
        if (_reusable) _respawnAt = Time.time + _respawnSeconds;
    }

    void TickConsume()
    {
        if (_reusable)
        {
            // 回復の結晶: 縮んで消え、時間が来たら戻る
            _consumeT += Time.deltaTime / 0.18f;
            float k = Mathf.Max(0f, 1f - _consumeT);
            Transform vis = _anchorVisual != null ? _anchorVisual : transform;
            if (Time.time < _respawnAt)
            {
                vis.localScale = Vector3.one * (vis == transform ? VisualScale : 1f) * k;
                if (_light != null) _light.intensity = 3f * k;
                return;
            }
            vis.localScale = Vector3.one * (vis == transform ? VisualScale : 1f);
            _state = State.Stuck;
            if (!s_stuck.Contains(this)) s_stuck.Add(this);
            SpawnSpark(transform.position, 0.35f);
            return;
        }
        _consumeT += Time.unscaledDeltaTime / 0.18f;
        float s = Mathf.Max(0f, 1f - _consumeT);
        transform.localScale = Vector3.one * s;
        if (_light != null) _light.intensity = 4f * s;
        if (_consumeT >= 1f)
            Destroy(gameObject);
    }

    /// <summary>照準の先にある、食いつける杭。無ければ null。</summary>
    public static MagicStake FindBiteTarget(Vector3 playerPos, Camera cam)
    {
        if (cam == null)
            return null;
        MagicStakeSettings set = MagicStakeSettings.Get();
        // 投げたばかりでまだ飛んでいる杭が届くなら、それを最優先（投げてすぐ R で追いかけて飛ぶ）
        if (set.biteFlyingStake && s_lastThrown != null && s_lastThrown.IsFlying
            && (s_lastThrown.transform.position - playerPos).sqrMagnitude <= set.biteRange * set.biteRange)
            return s_lastThrown;
        if (s_stuck.Count == 0)
            return null;
        Vector3 camPos = cam.transform.position;
        Vector3 fwd = cam.transform.forward;
        MagicStake best = null;
        float bestAngle = set.biteAimDegrees;
        for (int i = 0; i < s_stuck.Count; i++)
        {
            MagicStake s = s_stuck[i];
            if (s == null || !s.IsAvailable)
                continue;
            Vector3 p = s.BitePoint;
            if ((p - playerPos).sqrMagnitude > set.biteRange * set.biteRange)
                continue;
            Vector3 to = p - camPos;
            float ang = Vector3.Angle(fwd, to);
            if (ang > bestAngle)
                continue;
            // 間に壁があれば届かない（杭の手前 0.4m まで見る）
            Vector3 eye = playerPos + Vector3.up * 1.4f;
            Vector3 d = (p + s.SurfaceNormal * 0.25f) - eye;
            float dist = d.magnitude;
            if (dist > 0.5f && Physics.Raycast(eye, d / dist, out RaycastHit hit, dist - 0.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !hit.collider.transform.root.CompareTag("Player"))
                continue;
            best = s;
            bestAngle = ang;
        }
        return best;
    }

    static void SpawnSpark(Vector3 at, float size)
    {
        var go = new GameObject("MagicStakeSpark");
        go.transform.position = at;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f * size * 4f, 0.07f * size * 4f);
        main.startColor = new Color(GlowColor.r, GlowColor.g, GlowColor.b, 1f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0.6f;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(18 * size * 3f)) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Sphere;
        sh.radius = 0.05f;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
        ps.Play();
        Destroy(go, 1f);
    }
}
