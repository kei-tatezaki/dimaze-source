using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 草の種（2026-11-16 本人「植え付けて草が生えてダメージを喰らう」）。
///
/// <para>
/// 草の属性で当てた相手に種が付く。足もとから芽が少しずつ伸び、<see cref="SproutSeconds"/> 秒後に
/// 草が一気に生えて弾け、その相手と周りの敵にダメージが入る。
/// 種が付いている間にもう一度当てると種が増える（最大 <see cref="MaxStacks"/>）。生える草も大きく、ダメージも足し算。
/// </para>
/// 炎（燃え続ける）・氷（冷やす）・水（溺れる）と違う「時間差でまとめて弾ける」属性。
/// 今は無属性突進が草の属性になったとき（草の魂）だけ付く（<see cref="PlayerSpinChargeSkill"/>）。
/// </summary>
[DisallowMultipleComponent]
public sealed class GrassSeed : MonoBehaviour
{
    /// <summary>OFF で種を付けない。</summary>
    public static bool Enabled = true;
    /// <summary>種が付いてから草が生えるまで（秒）。</summary>
    public static float SproutSeconds = 2f;
    /// <summary>当てたダメージに対する、生える草のダメージの割合（種 1 つぶん）。</summary>
    public static float DamagePerHitRatio = 0.5f;
    /// <summary>種が増える上限。</summary>
    public const int MaxStacks = 3;
    /// <summary>周りの敵に入る範囲（m）と割合。</summary>
    public static float SplashRadius = 2.2f;
    public static float SplashRatio = 0.5f;

    /// <summary>草が生えている間（からまって遅くなる）の秒数と、そのときの速さの倍率（2026-11-16 本人「生えてる間は動きを遅く」）。</summary>
    public static float EntangleSeconds = 3f;
    public static float EntangleSpeedScale = 0.4f;

    // ── プレイヤーにも（2026-11-16 本人「草属性の突進を受けたら Player にも草が生える」）──
    /// <summary>OFF でプレイヤーには付かない（前の動き）。</summary>
    public static bool PlayerEnabled = true;
    /// <summary>プレイヤーが草にからまっている間の速さ（敵の 0.4 倍だと逃げられず理不尽なので緩め）。</summary>
    public static float PlayerEntangleSpeedScale = 0.6f;
    /// <summary>プレイヤーに生える草のダメージの割合（当たった一撃に対して）。</summary>
    public static float PlayerDamagePerHitRatio = 0.25f;
    /// <summary>芽が出る前にダッシュの踏み込みをすると、種を振り落とせる（スタミナ 20 を払って外す判断）。</summary>
    public static bool ShakeOffByDash = true;
    bool _isPlayer;
    SimplePlayerController _playerMove;

    Health _target;
    Transform _source;
    float _damage;
    int _stacks;
    float _plantedAt;
    GrassBladesFx _buds;
    // 体に刺さった種（2026-11-16 本人「種から草が出てくるエフェクト」）: 種が光って脈打ち、種から小さな芽が伸びる
    Transform _seed;
    GrassBladesFx _seedSprouts;
    Material _seedMat;
    Light _seedLight;

    /// <summary>種を付ける（付いていれば増やす）。<paramref name="hitDamage"/> は当てた一撃のダメージ。</summary>
    public static void Plant(Health target, Transform source, float hitDamage)
    {
        if (!Enabled || target == null || target.IsDead || hitDamage <= 0f)
            return;
        bool isPlayer = target.CompareTag("Player");
        if (isPlayer && !PlayerEnabled)
            return;
        GrassSeed seed = target.GetComponent<GrassSeed>();
        if (seed == null)
        {
            seed = target.gameObject.AddComponent<GrassSeed>();
            seed._target = target;
            seed._plantedAt = Time.time;
            seed._isPlayer = isPlayer;
            if (isPlayer)
                seed._playerMove = target.GetComponentInChildren<SimplePlayerController>() ?? target.GetComponentInParent<SimplePlayerController>();
        }
        seed._source = source;
        seed.AddStack(hitDamage);
    }

    void AddStack(float hitDamage)
    {
        if (_stacks >= MaxStacks)
            return;
        _stacks++;
        _damage += hitDamage * (_isPlayer ? PlayerDamagePerHitRatio : DamagePerHitRatio);
        Vector3 at = _target.transform.position + Vector3.up * 1f;
        ElementHitVfx.SpawnElementBurst(ElementKind.Grass, at, 0.45f);   // 種が刺さった
        if (_buds == null)
            _buds = GrassBladesFx.Spawn(Ground(_target.transform.position), 0.5f, 9, grow: false);
        _buds.SetCount(6 + _stacks * 4);
        if (_seed == null)
            BuildSeed();
        else
            _seed.localScale *= 1.15f;   // 種が増えると少し大きく
        if (_seedSprouts != null)
            _seedSprouts.SetCount(3 + _stacks * 2);
    }

    void BuildSeed()
    {
        // 当たった側（プレイヤーの方）の体の表面に種を埋める
        Bounds b = BodyBounds();
        Vector3 toSource = _source != null ? (_source.position - b.center) : _target.transform.forward;
        toSource.y = 0f;
        if (toSource.sqrMagnitude < 1e-4f) toSource = _target.transform.forward;
        toSource.Normalize();
        float r = Mathf.Max(0.2f, Mathf.Min(b.extents.x, b.extents.z));
        Vector3 at = b.center + toSource * r * 0.85f + Vector3.up * b.extents.y * 0.25f;

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "GrassSeed";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(_target.transform, true);
        go.transform.position = at;
        go.transform.rotation = Quaternion.LookRotation(toSource, Vector3.up);
        go.transform.localScale = new Vector3(0.11f, 0.11f, 0.16f) / Mathf.Max(0.01f, _target.transform.lossyScale.x);
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        _seedMat = new Material(sh != null ? sh : Shader.Find("Unlit/Color")) { hideFlags = HideFlags.DontSave };
        var mr = go.GetComponent<Renderer>();
        mr.sharedMaterial = _seedMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _seed = go.transform;

        var lg = new GameObject("SeedLight");
        lg.transform.SetParent(_seed, false);
        _seedLight = lg.AddComponent<Light>();
        _seedLight.type = LightType.Point;
        _seedLight.color = new Color(0.5f, 1f, 0.4f);
        _seedLight.range = 1.6f;
        _seedLight.shadows = LightShadows.None;

        // 種から外へ伸びる小さな芽（芽の「上」を体の外向きにする）
        _seedSprouts = GrassBladesFx.Spawn(at, 0.05f, 5, grow: false);
        _seedSprouts.transform.SetParent(_target.transform, true);
        _seedSprouts.transform.rotation = Quaternion.FromToRotation(Vector3.up, (toSource + Vector3.up * 0.6f).normalized);
        _seedSprouts.SetHeight01(0.05f);
    }

    Bounds BodyBounds()
    {
        Bounds b = new Bounds(_target.transform.position + Vector3.up * 0.6f, new Vector3(0.8f, 1.2f, 0.8f));
        bool any = false;
        foreach (var c in _target.GetComponentsInChildren<Collider>())
        {
            if (c.isTrigger) continue;
            if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
        }
        return b;
    }

    void Update()
    {
        if (_target == null)
        {
            Destroy(this);
            return;
        }
        float t = (Time.time - _plantedAt) / Mathf.Max(0.1f, SproutSeconds);
        // プレイヤー: 芽が出る前にダッシュで踏み込んだら、種が振り落とされる
        if (_isPlayer && ShakeOffByDash && _playerMove != null && _playerMove.IsDashBursting && Time.time - _plantedAt > 0.1f)
        {
            ShakeOff();
            return;
        }
        if (_buds != null)
        {
            // 芽が足もとで少しずつ伸びる（相手に付いていく）
            _buds.transform.position = Ground(_target.transform.position);
            _buds.SetHeight01(Mathf.Lerp(0.08f, 0.35f, Mathf.Clamp01(t)) * (0.85f + 0.15f * _stacks));
        }
        float k = Mathf.Clamp01(t);
        if (_seed != null)
        {
            // 生える直前ほど速く・強く脈打つ
            float beat = Mathf.Sin(Time.time * Mathf.Lerp(6f, 22f, k)) * 0.5f + 0.5f;
            Color c = Color.Lerp(new Color(0.35f, 0.25f, 0.1f), new Color(0.6f, 1f, 0.35f), Mathf.Lerp(0.2f, 1f, k) * (0.6f + 0.4f * beat)) * Mathf.Lerp(1f, 2.4f, k * beat);
            if (_seedMat.HasProperty("_BaseColor")) _seedMat.SetColor("_BaseColor", c); else _seedMat.color = c;
            if (_seedLight != null) _seedLight.intensity = Mathf.Lerp(0.3f, 2.5f, k) * (0.5f + 0.5f * beat);
        }
        if (_seedSprouts != null)
            _seedSprouts.SetHeight01(Mathf.Lerp(0.05f, 0.45f, k));
        if (t >= 1f || _target.IsDead)
            Sprout();
    }

    void Sprout()
    {
        Vector3 feet = Ground(_target.transform.position);
        float size = 0.8f + 0.25f * _stacks;
        if (_buds != null) { Destroy(_buds.gameObject); _buds = null; }
        Vector3 seedAt = _seed != null ? _seed.position : feet + Vector3.up * 0.8f;
        DestroySeed();

        // 種が弾けて、足もとから草が一気に生える（生えている間はからまって遅くなる）
        ElementHitVfx.SpawnElementBurst(ElementKind.Grass, seedAt, 0.7f * size);
        var grass = GrassBladesFx.Spawn(feet, 0.85f * size, 18 + 8 * _stacks, grow: true);   // 体のまわりに見えるよう広め
        grass.SetHeight01(1.1f * size);
        if (!_target.IsDead && EntangleSeconds > 0f)
        {
            grass.Hold(EntangleSeconds, _target.transform);
            GrassEntangle.Apply(_target, EntangleSeconds, _isPlayer ? PlayerEntangleSpeedScale : EntangleSpeedScale);
        }
        ElementHitVfx.SpawnElementBurst(ElementKind.Grass, feet + Vector3.up * 0.8f, 0.9f * size);
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Grass);
        ElementShockRing.Spawn(feet + Vector3.up * 0.04f, e.glowColor, SplashRadius, 0.35f);
        if (e.breakClip != null)
            CombatOneShotAudio.PlayAtPoint(e.breakClip, feet, e.breakVolume * 0.7f, 1.15f, 1.3f);

        Transform src = _source != null ? _source : transform;
        if (!_target.IsDead)
            Hit(_target, _damage, feet, src);

        // 周りの敵にも（プレイヤーに生えた草は周りに広げない）
        float splash = _isPlayer ? 0f : _damage * SplashRatio;
        if (splash > 0f && SplashRadius > 0f)
        {
            var seen = new HashSet<Health>();
            int n = Physics.OverlapSphereNonAlloc(feet + Vector3.up * 0.8f, SplashRadius, s_overlap, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                Health h = s_overlap[i] != null ? s_overlap[i].GetComponentInParent<Health>() : null;
                if (h == null || h == _target || h.IsDead || h.CompareTag("Player") || h.GetComponent<EnemyCombatVitality>() == null || !seen.Add(h))
                    continue;
                Hit(h, splash, feet, src);
            }
        }
        Debug.Log($"[GrassSeed] {name}: 草が生えた（種 {_stacks}）ダメージ {_damage:0.#}・周り {splash:0.#}");
        Destroy(this);
    }

    static readonly Collider[] s_overlap = new Collider[32];

    /// <summary>種を振り落とす（ダッシュの踏み込み）。小さく弾けて消える。ダメージ・からまりは無し。</summary>
    void ShakeOff()
    {
        Vector3 at = _seed != null ? _seed.position : _target.transform.position + Vector3.up * 1f;
        ElementHitVfx.SpawnElementBurst(ElementKind.Grass, at, 0.35f);
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Grass);
        if (e.breakClip != null)
            CombatOneShotAudio.PlayAtPoint(e.breakClip, at, e.breakVolume * 0.35f, 1.5f, 1.7f);
        Debug.Log($"[GrassSeed] {name}: ダッシュで種を振り落とした");
        Destroy(this);
    }

    static void Hit(Health h, float amount, Vector3 at, Transform source)
    {
        var ctx = DamageHitContext.AtPoint(h.transform.position + Vector3.up * 0.8f, -1, source).AsSkillDamage();
        CombatHit.Apply(h, amount, in ctx, HitFeedback.Magic);
    }

    void OnDestroy()
    {
        if (_buds != null) Destroy(_buds.gameObject);
        DestroySeed();
    }

    void DestroySeed()
    {
        if (_seed != null) Destroy(_seed.gameObject);
        if (_seedSprouts != null) Destroy(_seedSprouts.gameObject);
        if (_seedMat != null) Destroy(_seedMat);
        _seed = null; _seedSprouts = null; _seedMat = null; _seedLight = null;
    }

    static Vector3 Ground(Vector3 p)
    {
        if (Physics.Raycast(p + Vector3.up * 0.8f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return hit.point;
        return p;
    }
}

/// <summary>地面から生える草の束（細い三角の葉を輪に並べた 1 つのメッシュ）。根元は濃い緑、先は若葉色。</summary>
public sealed class GrassBladesFx : MonoBehaviour
{
    MeshFilter _mf;
    Mesh _mesh;
    float _radius;
    int _count;
    int _seed;
    bool _grow;
    float _born;
    float _height = 1f;
    float _hold;          // 生えたまま残る秒数（からまっている間）
    Transform _follow;    // 付いていく相手（からまった敵の足もと）

    /// <summary>生えた草を seconds 秒残し、follow の足もとに付いていく。</summary>
    public void Hold(float seconds, Transform follow)
    {
        _hold = Mathf.Max(0f, seconds);
        _follow = follow;
    }

    static Material s_mat;

    public static GrassBladesFx Spawn(Vector3 at, float radius, int count, bool grow)
    {
        var go = new GameObject(grow ? "GrassSprout" : "GrassBuds");
        go.transform.position = at;
        go.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        var fx = go.AddComponent<GrassBladesFx>();
        fx._radius = radius;
        fx._count = Mathf.Max(3, count);
        fx._seed = Random.Range(0, 99999);
        fx._grow = grow;
        fx._born = Time.time;
        fx.Build();
        return fx;
    }

    public void SetCount(int count)
    {
        count = Mathf.Max(3, count);
        if (count == _count) return;
        _count = count;
        Build();
    }

    public void SetHeight01(float h)
    {
        _height = h;
        if (!_grow) transform.localScale = new Vector3(1f, Mathf.Max(0.01f, _height), 1f);
    }

    void Build()
    {
        if (_mf == null)
        {
            _mf = gameObject.AddComponent<MeshFilter>();
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Mat();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _mesh = new Mesh { name = "GrassBlades" };
            _mesh.MarkDynamic();
            _mf.sharedMesh = _mesh;
        }
        var rnd = new System.Random(_seed);
        float R() => (float)rnd.NextDouble();
        var v = new List<Vector3>();
        var c = new List<Color>();
        var tri = new List<int>();
        Color root = new Color(0.08f, 0.32f, 0.06f, 1f), mid = new Color(0.25f, 0.68f, 0.18f, 1f), tip = new Color(0.78f, 1f, 0.45f, 1f);
        for (int i = 0; i < _count; i++)
        {
            float a = (i + R() * 0.7f) / _count * Mathf.PI * 2f;
            float r = _radius * Mathf.Lerp(0.25f, 1f, Mathf.Sqrt(R()));
            Vector3 basePos = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            Vector3 outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            float h = Mathf.Lerp(0.5f, 1f, R());
            float w = Mathf.Lerp(0.09f, 0.17f, R());
            Vector3 side = Vector3.Cross(Vector3.up, outward).normalized * w * 0.5f;
            Vector3 lean = outward * Mathf.Lerp(0.1f, 0.35f, R()) * h + side * (R() - 0.5f) * 4f;
            Vector3 midPos = basePos + Vector3.up * h * 0.55f + lean * 0.4f;
            Vector3 tipPos = basePos + Vector3.up * h + lean;
            int s = v.Count;
            // 2 段の葉（根元の幅 → 途中で細く → 先）。両面に見えるよう裏も張る
            v.Add(basePos - side); v.Add(basePos + side); v.Add(midPos - side * 0.55f); v.Add(midPos + side * 0.55f); v.Add(tipPos);
            c.Add(root); c.Add(root); c.Add(mid); c.Add(mid); c.Add(tip);
            tri.AddRange(new[] { s, s + 2, s + 1, s + 1, s + 2, s + 3, s + 2, s + 4, s + 3 });
            tri.AddRange(new[] { s, s + 1, s + 2, s + 1, s + 3, s + 2, s + 2, s + 3, s + 4 });
        }
        _mesh.Clear();
        _mesh.SetVertices(v);
        _mesh.SetColors(c);
        _mesh.SetTriangles(tri, 0);
        _mesh.RecalculateBounds();
        _mesh.RecalculateNormals();
    }

    static Material Mat()
    {
        if (s_mat != null) return s_mat;
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        s_mat = new Material(sh) { name = "GrassBlades", hideFlags = HideFlags.DontSave };
        if (s_mat.HasProperty("_BaseColor")) s_mat.SetColor("_BaseColor", new Color(1.05f, 1.05f, 1.05f, 1f));
        if (s_mat.HasProperty("_Cull")) s_mat.SetFloat("_Cull", 0f);
        return s_mat;
    }

    void Update()
    {
        if (!_grow)
            return;
        // 一気に伸びる（少し行き過ぎて戻る）→ 少し揺れて → 地面へ沈んで消える
        float t = Time.time - _born;
        float stay = 0.75f + _hold;
        if (_follow != null)
        {
            Vector3 p = _follow.position;
            if (Physics.Raycast(p + Vector3.up * 0.8f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) p = hit.point;
            transform.position = p;
        }
        float y;
        if (t < 0.12f) y = Mathf.SmoothStep(0f, 1.15f, t / 0.12f);
        else if (t < 0.22f) y = Mathf.Lerp(1.15f, 1f, (t - 0.12f) / 0.1f);
        else if (t < stay) y = 1f + Mathf.Sin((t - 0.22f) * (_hold > 0f ? 5f : 18f)) * 0.03f;
        else if (t < stay + 0.35f) y = Mathf.Lerp(1f, 0f, (t - stay) / 0.35f);
        else { Destroy(gameObject); return; }
        transform.localScale = new Vector3(1f, Mathf.Max(0.01f, y * _height), 1f);
    }

    void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }
}

/// <summary>
/// 生えた草にからまって遅くなる（2026-11-16 本人「生えてる間は動きを遅くしよう」）。
/// 動いた分をフレームごとに縮める（NavMeshAgent でも自前の移動でも効く）。動きのアニメもゆっくりに。
/// </summary>
[DisallowMultipleComponent]
public sealed class GrassEntangle : MonoBehaviour
{
    float _until;
    float _scale = 0.4f;
    Vector3 _last;
    bool _hasLast;
    UnityEngine.AI.NavMeshAgent _agent;
    Animator[] _animators;
    float[] _animSpeeds;

    // プレイヤーは位置を引き戻さず、移動の速さに掛ける（CharacterController と取り合わないように）。FrostStatus.PlayerMoveSpeedMultiplier から読む
    static float s_playerUntil, s_playerScale = 1f;
    public static float PlayerMoveSpeedMultiplier => Time.time < s_playerUntil ? s_playerScale : 1f;

    public static void Apply(Health target, float seconds, float speedScale)
    {
        if (target == null || target.IsDead || seconds <= 0f) return;
        if (target.CompareTag("Player"))
        {
            s_playerUntil = Mathf.Max(s_playerUntil, Time.time + seconds);
            s_playerScale = Mathf.Clamp01(speedScale);
            return;
        }
        var e = target.GetComponent<GrassEntangle>();
        if (e == null) e = target.gameObject.AddComponent<GrassEntangle>();
        e._until = Mathf.Max(e._until, Time.time + seconds);
        e._scale = Mathf.Clamp01(speedScale);
    }

    void OnEnable()
    {
        _agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        _animators = GetComponentsInChildren<Animator>();
        _animSpeeds = new float[_animators.Length];
        for (int i = 0; i < _animators.Length; i++) { _animSpeeds[i] = _animators[i].speed; _animators[i].speed = _animSpeeds[i] * Mathf.Lerp(_scale, 1f, 0.35f); }
        _last = transform.position;
        _hasLast = true;
    }

    void LateUpdate()
    {
        var h = GetComponent<Health>();
        if (Time.time >= _until || (h != null && h.IsDead)) { Destroy(this); return; }
        Vector3 p = transform.position;
        if (_hasLast)
        {
            Vector3 d = p - _last;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude > 1e-8f)
            {
                Vector3 np = _last + flat * _scale + Vector3.up * d.y;
                transform.position = np;
                if (_agent != null && _agent.enabled && _agent.isOnNavMesh) _agent.nextPosition = np;
                p = np;
            }
        }
        _last = p;
    }

    void OnDisable() => Restore();
    void OnDestroy() => Restore();

    void Restore()
    {
        if (_animators == null) return;
        for (int i = 0; i < _animators.Length; i++) if (_animators[i] != null) _animators[i].speed = _animSpeeds[i];
        _animators = null;
    }
}
