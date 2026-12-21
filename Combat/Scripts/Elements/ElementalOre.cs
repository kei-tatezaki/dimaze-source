using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 属性鉱石（雷晶石・焔晶石・蝕晶石・氷晶石）。壊すとプレイヤーに属性バフが付く。設計: 属性鉱石_設計.md
///
/// <para>
/// 見た目（岩と結晶のメッシュ）はエディタの <c>DIMAZE &gt; Elements &gt; Build Element Ores</c> がプレハブに焼き込む。
/// 光・粒・稲妻などの動く部分は実行時にここで足す（<see cref="ElementFx"/>）。
/// </para>
///
/// <para>
/// 当てる側は <see cref="ApplyOreHit"/> を呼ぶだけ。何回当てられるか（1 振り 1 回）は当てる側が管理する ――
/// 壺（PotBreakable）と同じ並び。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class ElementalOre : MonoBehaviour, IOreHittable
{
    [SerializeField] ElementKind kind = ElementKind.Thunder;
    [SerializeField, Min(1)] int durability = 6;

    [Header("見た目（ビルダーが入れる）")]
    [SerializeField] Transform visualRoot;
    [Tooltip("結晶。小さい順に並べる（削れるたびに小さいほうから欠ける）。")]
    [SerializeField] List<Renderer> crystals = new List<Renderer>();
    [SerializeField] List<Transform> crystalTips = new List<Transform>();
    [SerializeField] Light glowLight;
    [SerializeField] Collider bodyCollider;

    [Header("光")]
    [SerializeField, Min(0f)] float lightIntensity = 1.6f;
    [SerializeField, Min(0f)] float emissionBase = 0.45f;

    int _hp;
    bool _broken;
    float _flash;
    float _punch;
    int _stage;
    MaterialPropertyBlock _mpb;
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
    Color _emissionColor;
    GameObject _ambient;
    ElementBoltFlicker _bolts;
    Vector3 _baseScale;

    public ElementKind Kind => kind;
    public bool IsBroken => _broken;
    public int Remaining => _hp;
    public int MaxDurability => durability;

    void Awake()
    {
        _hp = durability;
        _mpb = new MaterialPropertyBlock();
        if (visualRoot == null)
            visualRoot = transform;
        _baseScale = visualRoot.localScale;
        if (bodyCollider == null)
            bodyCollider = GetComponent<Collider>();

        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        _emissionColor = e.color;
        if (glowLight != null)
        {
            glowLight.color = e.glowColor;
            glowLight.intensity = lightIntensity;
        }
    }

    void Start()
    {
        BuildAmbient();
        ApplyEmission();

        // 頭上の耐久バー（1 升 = 耐久 1）。高さは結晶の頂点の少し上（生えてくる途中で縮んでいても、ローカルの高さで決める）
        Bounds b = ResolveVisualBounds();
        float scaleY = Mathf.Max(0.01f, transform.lossyScale.y);
        ElementalOreHpBar.Create(this, (b.max.y - transform.position.y) / scaleY + 0.45f);
    }

    // ── 当てる側から ────────────────────────────────────

    /// <summary>
    /// 1 発ぶん当てる。<paramref name="amount"/> は削り量（<see cref="OreHitRules"/>）。
    /// 0 なら削れずに弾かれる演出だけ出す。壊れていたら false。
    /// </summary>
    public bool ApplyOreHit(int amount, Vector3 hitPoint, Transform attacker)
    {
        if (_broken)
            return false;

        ElementCatalog cat = ElementCatalog.Instance;
        ElementCatalog.Entry e = cat.Get(kind);

        // 画面上部に、敵の体力と同じ札で耐久を出す（削る前に知らせる）。
        if (attacker != null && attacker.root.CompareTag("Player"))
            EnemyTargetScreenHealthBar.NotifyBreakableHit(this, ResolveOreName(e));

        if (amount <= 0)
        {
            PlayClink(hitPoint);
            _punch = 0.35f;
            return true;
        }

        _hp = Mathf.Max(0, _hp - amount);
        _flash = 1f;
        _punch = 1f;

        PlayRandom(cat.oreHitClips, hitPoint, 0.8f, 0.92f, 1.05f);
        PlayRandom(cat.oreCrystalClips, hitPoint, 0.55f, 1.05f, 1.25f);
        SpawnChips(hitPoint, e, 10 + amount * 4);

        int stage = _hp <= 0 ? 3 : _hp <= 2 ? 2 : _hp <= 4 ? 1 : 0;
        while (_stage < stage && _stage < 2)
        {
            _stage++;
            ChipOffCrystals(_stage == 1 ? 1 : 2, e);
        }

        if (_hp <= 0)
            Break(attacker, e);
        else
            ApplyEmission();

        return true;
    }

    // ── 壊れる ──────────────────────────────────────────

    void Break(Transform attacker, ElementCatalog.Entry e)
    {
        _broken = true;
        ElementCatalog cat = ElementCatalog.Instance;

        if (bodyCollider != null)
            bodyCollider.enabled = false;
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
            c.enabled = false;
        NavMeshObstacle obstacle = GetComponent<NavMeshObstacle>();
        if (obstacle != null)
            obstacle.enabled = false;

        Vector3 center = ResolveCenter();
        // 音は 3 層: 結晶の割れる音（共通）＋岩の重い音（低め）＋属性の音（雷鳴・炎の噴き出し・毒のしぶき・氷の鈴）
        PlayRandom(cat.oreBreakClips, center, 0.9f, 0.95f, 1.05f);
        PlayRandom(cat.oreHitClips, center, 0.75f, 0.7f, 0.8f);
        if (e.breakClip != null)
            CombatOneShotAudio.PlayAtPoint(e.breakClip, center, e.breakVolume, 0.96f, 1.04f);

        SpawnShatter(center, e);

        if (visualRoot != null)
        {
            foreach (Renderer r in visualRoot.GetComponentsInChildren<Renderer>(true))
                r.enabled = false;
        }

        if (_ambient != null)
            ElementFx.StopAndDestroy(_ambient, 2.5f);

        // バフはすぐ付ける。光の粒は「どこから来たか」を見せる演出で、到着を待つと手応えが遅れる。
        PlayerElementBuffController buff = PlayerElementBuffController.ResolveForPlayer(attacker);
        if (buff != null)
        {
            buff.Apply(kind);
            ElementAbsorbStream.Spawn(center, buff.transform, e);
        }

        if (glowLight != null)
            StartCoroutine(FadeLightAndDestroy());
        else
            Destroy(gameObject, 3f);
    }

    System.Collections.IEnumerator FadeLightAndDestroy()
    {
        float t = 0f;
        float start = lightIntensity * 4f;
        while (t < 0.6f)
        {
            t += Time.deltaTime;
            if (glowLight != null)
                glowLight.intensity = Mathf.Lerp(start, 0f, t / 0.6f);
            yield return null;
        }

        if (glowLight != null)
            glowLight.enabled = false;
        Destroy(gameObject, 2.5f);
    }

    // ── 毎フレーム ─────────────────────────────────────

    void Update()
    {
        if (_broken)
            return;

        float dt = Time.deltaTime;
        if (_flash > 0f)
        {
            _flash = Mathf.Max(0f, _flash - dt * 4f);
            ApplyEmission();
        }

        if (_punch > 0f)
        {
            _punch = Mathf.Max(0f, _punch - dt * 7f);
            float squash = Mathf.Sin(_punch * Mathf.PI) * 0.06f * _punch;
            if (visualRoot != null)
                visualRoot.localScale = new Vector3(
                    _baseScale.x * (1f + squash),
                    _baseScale.y * (1f - squash),
                    _baseScale.z * (1f + squash));
        }

        if (glowLight != null)
            glowLight.intensity = ResolveLightIntensity();
    }

    float ResolveLightIntensity()
    {
        float t = Time.time;
        float wobble;
        switch (kind)
        {
            case ElementKind.Fire:
                wobble = 0.85f + Mathf.PerlinNoise(t * 6f, 0.3f) * 0.35f;
                break;
            case ElementKind.Thunder:
                wobble = 0.9f + Mathf.Sin(t * 2.2f) * 0.08f;
                break;
            default:
                wobble = 0.9f + Mathf.Sin(t * 1.4f) * 0.1f;
                break;
        }

        // 削れるほど中の光が漏れる。
        float leak = 1f + _stage * 0.35f;
        return lightIntensity * wobble * leak + _flash * lightIntensity * 1.5f;
    }

    void ApplyEmission()
    {
        float intensity = emissionBase * (1f + _stage * 0.6f) + _flash * 3f;
        Color c = _emissionColor * intensity;
        for (int i = 0; i < crystals.Count; i++)
        {
            Renderer r = crystals[i];
            if (r == null)
                continue;
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(EmissionId, c);
            r.SetPropertyBlock(_mpb);
        }
    }

    // ── 欠ける・砕ける ─────────────────────────────────

    void ChipOffCrystals(int count, ElementCatalog.Entry e)
    {
        // 小さい順に並んでいる。いちばん大きい（最後の）1 本は最後まで残す。
        int removed = 0;
        for (int i = 0; i < crystals.Count - 1 && removed < count; i++)
        {
            Renderer r = crystals[i];
            if (r == null || !r.enabled)
                continue;

            r.enabled = false;
            removed++;
            SpawnShardBurst(r.bounds.center, e, 6, 2.2f, 0.12f);
        }
    }

    void SpawnChips(Vector3 point, ElementCatalog.Entry e, int count)
    {
        // 結晶のかけら
        SpawnShardBurst(point, e, Mathf.Max(3, count / 2), 3f, 0.07f);

        // 光の粒
        ElementFx.Recipe sparks = ElementFx.Defaults;
        sparks.life = new Vector2(0.15f, 0.4f);
        sparks.speed = new Vector2(2f, 5f);
        sparks.size = new Vector2(0.03f, 0.07f);
        sparks.colorA = e.color;
        sparks.colorB = e.accentColor;
        sparks.gravity = 0.6f;
        sparks.stretch = true;
        sparks.stretchScale = 0.04f;
        sparks.radius = 0.05f;
        sparks.fadeIn = 0.01f;
        ElementFx.Burst("OreSparks", point, Quaternion.identity, sparks, count);

        // 岩の粉
        ElementFx.Recipe dust = ElementFx.Defaults;
        dust.life = new Vector2(0.5f, 0.9f);
        dust.speed = new Vector2(0.4f, 1.2f);
        dust.size = new Vector2(0.15f, 0.3f);
        dust.colorA = new Color(0.35f, 0.32f, 0.3f, 0.45f);
        dust.colorB = new Color(0.25f, 0.23f, 0.22f, 0.35f);
        dust.alphaBlend = true;
        dust.sizeEnd = 1.8f;
        dust.gravity = 0.05f;
        ElementFx.Burst("OreDust", point, Quaternion.identity, dust, 5);
    }

    void SpawnShardBurst(Vector3 point, ElementCatalog.Entry e, int count, float speed, float size)
    {
        var holder = new GameObject("OreShards");
        holder.transform.position = point;
        ElementFx.Recipe r = ElementFx.Defaults;
        r.rate = 0f;
        r.life = new Vector2(0.9f, 1.5f);
        r.speed = new Vector2(speed * 0.5f, speed);
        r.size = new Vector2(size * 0.6f, size * 1.2f);
        r.gravity = 2.2f;
        r.radius = 0.08f;
        r.fadeIn = 0.01f;
        r.fadeOut = 0.8f;
        r.randomRotation = true;
        ParticleSystem ps = ElementFx.Build("ps", holder.transform, Vector3.zero, r);
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.duration = 0.1f;
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
        rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
        rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

        var collision = ps.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.bounce = 0.35f;
        collision.dampen = 0.4f;
        collision.lifetimeLoss = 0f;
        collision.quality = ParticleSystemCollisionQuality.Medium;
        collision.collidesWith = ~0;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = ElementFx.ShardMesh;
        renderer.alignment = ParticleSystemRenderSpace.World;
        Material crystalMat = e.crystalMaterial != null ? e.crystalMaterial : ElementCatalog.Instance.particleAdditive;
        renderer.sharedMaterial = crystalMat;

        ps.Play(true);
        ps.Emit(Mathf.Max(1, count));
        Destroy(holder, 2.5f);
    }

    void SpawnShatter(Vector3 center, ElementCatalog.Entry e)
    {
        SpawnShardBurst(center, e, 26, 5f, 0.14f);
        SpawnShardBurst(center + Vector3.down * 0.3f, e, 10, 3f, 0.22f);

        ElementFx.Recipe flash = ElementFx.Defaults;
        flash.life = new Vector2(0.18f, 0.25f);
        flash.speed = Vector2.zero;
        flash.size = new Vector2(2.2f, 2.6f);
        flash.colorA = ElementFx.WithAlpha(e.color, 0.8f);
        flash.colorB = ElementFx.WithAlpha(e.accentColor, 0.8f);
        flash.fadeIn = 0.01f;
        flash.fadeOut = 0.2f;
        flash.sizeEnd = 1.6f;
        ElementFx.Burst("OreFlash", center, Quaternion.identity, flash, 2);

        ElementFx.Recipe sparks = ElementFx.Defaults;
        sparks.life = new Vector2(0.3f, 0.8f);
        sparks.speed = new Vector2(3f, 8f);
        sparks.size = new Vector2(0.04f, 0.09f);
        sparks.colorA = e.color;
        sparks.colorB = e.accentColor;
        sparks.gravity = 0.8f;
        sparks.stretch = true;
        sparks.stretchScale = 0.05f;
        sparks.radius = 0.3f;
        sparks.fadeIn = 0.01f;
        ElementFx.Burst("OreShatterSparks", center, Quaternion.identity, sparks, 60);

        ElementFx.Recipe dust = ElementFx.Defaults;
        dust.life = new Vector2(0.8f, 1.4f);
        dust.speed = new Vector2(0.6f, 1.8f);
        dust.size = new Vector2(0.4f, 0.8f);
        dust.colorA = new Color(0.33f, 0.3f, 0.28f, 0.45f);
        dust.colorB = ElementFx.WithAlpha(e.color * 0.5f, 0.3f);
        dust.alphaBlend = true;
        dust.sizeEnd = 2f;
        dust.radius = 0.4f;
        ElementFx.Burst("OreShatterDust", center, Quaternion.identity, dust, 10);

        ElementHitVfx.SpawnOreBreak(kind, center, transform.position);
    }

    void PlayClink(Vector3 point)
    {
        ElementCatalog cat = ElementCatalog.Instance;
        PlayRandom(cat.oreClinkClips, point, 0.6f, 1.1f, 1.3f);

        ElementFx.Recipe sparks = ElementFx.Defaults;
        sparks.life = new Vector2(0.08f, 0.2f);
        sparks.speed = new Vector2(2.5f, 5f);
        sparks.size = new Vector2(0.02f, 0.04f);
        sparks.colorA = new Color(1f, 0.95f, 0.8f);
        sparks.colorB = Color.white;
        sparks.stretch = true;
        sparks.stretchScale = 0.03f;
        sparks.gravity = 0.5f;
        sparks.fadeIn = 0.01f;
        ElementFx.Burst("OreClink", point, Quaternion.identity, sparks, 8);
    }

    static void PlayRandom(AudioClip[] clips, Vector3 point, float volume, float pitchMin, float pitchMax)
    {
        if (clips == null || clips.Length == 0)
            return;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip != null)
            CombatOneShotAudio.PlayAtPoint(clip, point, volume, pitchMin, pitchMax);
    }

    Vector3 ResolveCenter()
    {
        if (bodyCollider != null)
            return bodyCollider.bounds.center;
        return transform.position + Vector3.up * 0.5f;
    }

    // ── 置いてあるだけのときの動き ──────────────────────

    void BuildAmbient()
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        _ambient = new GameObject("OreAmbient");
        _ambient.transform.SetParent(transform, false);

        Bounds b = ResolveVisualBounds();
        Vector3 top = transform.InverseTransformPoint(new Vector3(b.center.x, b.max.y, b.center.z));
        Vector3 mid = transform.InverseTransformPoint(b.center);
        Vector3 foot = transform.InverseTransformPoint(new Vector3(b.center.x, b.min.y + 0.05f, b.center.z));
        float width = Mathf.Max(b.extents.x, b.extents.z);

        switch (kind)
        {
            case ElementKind.Thunder:
            {
                _bolts = _ambient.AddComponent<ElementBoltFlicker>();
                _bolts.color = new Color(e.accentColor.r, e.accentColor.g, e.accentColor.b, 1f);
                _bolts.interval = new Vector2(0.9f, 2.6f);
                _bolts.flashSeconds = 0.1f;
                _bolts.width = 0.03f;
                _bolts.jitter = 0.22f;
                _bolts.lightningStyle = true;
                _bolts.Sampler = SampleTipPair;

                ElementFx.Recipe glints = ElementFx.Defaults;
                glints.rate = 4f;
                glints.life = new Vector2(0.06f, 0.14f);
                glints.speed = new Vector2(0.5f, 1.5f);
                glints.size = new Vector2(0.03f, 0.06f);
                glints.colorA = e.color;
                glints.colorB = e.accentColor;
                glints.stretch = true;
                glints.radius = width * 0.6f;
                glints.fadeIn = 0.01f;
                ElementFx.Build("Sparks", _ambient.transform, mid + Vector3.up * 0.2f, glints);
                break;
            }
            case ElementKind.Fire:
            {
                ElementFx.Recipe embers = ElementFx.Defaults;
                embers.rate = 9f;
                embers.life = new Vector2(1.2f, 2.2f);
                embers.speed = new Vector2(0.05f, 0.2f);
                embers.size = new Vector2(0.025f, 0.05f);
                embers.colorA = e.color;
                embers.colorB = e.accentColor;
                embers.drift = new Vector3(0f, 0.7f, 0f);
                embers.noise = 0.35f;
                embers.radius = width * 0.7f;
                ElementFx.Build("Embers", _ambient.transform, mid, embers);

                ElementFx.Recipe heat = ElementFx.Defaults;
                heat.rate = 5f;
                heat.life = new Vector2(0.6f, 1f);
                heat.speed = new Vector2(0f, 0.1f);
                heat.size = new Vector2(0.25f, 0.45f);
                heat.colorA = ElementFx.WithAlpha(e.color, 0.18f);
                heat.colorB = ElementFx.WithAlpha(e.accentColor, 0.12f);
                heat.drift = new Vector3(0f, 0.4f, 0f);
                heat.radius = width * 0.4f;
                heat.sizeEnd = 1.5f;
                ElementFx.Build("Heat", _ambient.transform, top + Vector3.down * 0.2f, heat);
                break;
            }
            case ElementKind.Poison:
            {
                ElementFx.Recipe bubbles = ElementFx.Defaults;
                bubbles.rate = 5f;
                bubbles.life = new Vector2(0.8f, 1.4f);
                bubbles.speed = new Vector2(0f, 0.05f);
                bubbles.size = new Vector2(0.05f, 0.11f);
                bubbles.colorA = ElementFx.WithAlpha(e.accentColor, 0.8f);
                bubbles.colorB = ElementFx.WithAlpha(e.color, 0.8f);
                bubbles.drift = new Vector3(0f, 0.25f, 0f);
                bubbles.radius = width * 0.6f;
                bubbles.sizeEnd = 1.4f;
                ElementFx.Build("Bubbles", _ambient.transform, mid, bubbles);

                ElementFx.Recipe mist = ElementFx.Defaults;
                mist.rate = 3f;
                mist.life = new Vector2(2.5f, 3.5f);
                mist.speed = new Vector2(0.05f, 0.15f);
                mist.size = new Vector2(0.6f, 1f);
                mist.colorA = ElementFx.WithAlpha(e.color * 0.8f, 0.16f);
                mist.colorB = ElementFx.WithAlpha(e.accentColor * 0.6f, 0.1f);
                mist.alphaBlend = true;
                mist.shape = ParticleSystemShapeType.Circle;
                mist.radius = width * 1.1f;
                mist.sizeEnd = 1.6f;
                ElementFx.Build("Mist", _ambient.transform, foot, mist);
                break;
            }
            default:
            {
                ElementFx.Recipe cold = ElementFx.Defaults;
                cold.rate = 4f;
                cold.life = new Vector2(2f, 3f);
                cold.speed = new Vector2(0.05f, 0.15f);
                cold.size = new Vector2(0.4f, 0.8f);
                cold.colorA = new Color(0.85f, 0.95f, 1f, 0.16f);
                cold.colorB = new Color(0.7f, 0.9f, 1f, 0.1f);
                cold.alphaBlend = true;
                cold.drift = new Vector3(0f, -0.05f, 0f);
                cold.shape = ParticleSystemShapeType.Circle;
                cold.radius = width * 1.1f;
                cold.sizeEnd = 1.8f;
                ElementFx.Build("ColdAir", _ambient.transform, foot, cold);

                ElementFx.Recipe glints = ElementFx.Defaults;
                glints.rate = 6f;
                glints.life = new Vector2(0.2f, 0.4f);
                glints.speed = Vector2.zero;
                glints.size = new Vector2(0.03f, 0.06f);
                glints.colorA = Color.white;
                glints.colorB = e.accentColor;
                glints.radius = width * 0.6f;
                ElementFx.Build("Glints", _ambient.transform, mid + Vector3.up * 0.2f, glints);
                break;
            }
        }
    }

    bool SampleTipPair(out Vector3 a, out Vector3 b)
    {
        a = b = default;
        int alive = 0;
        for (int i = 0; i < crystalTips.Count; i++)
            if (IsTipAlive(i)) alive++;
        if (alive < 2)
            return false;

        int ra = Random.Range(0, alive);
        int rb = (ra + 1 + Random.Range(0, alive - 1)) % alive;
        int ia = PickAliveTip(ra);
        int ib = PickAliveTip(rb);
        if (ia < 0 || ib < 0 || ia == ib)
            return false;

        a = crystalTips[ia].position;
        b = crystalTips[ib].position;
        return true;
    }

    bool IsTipAlive(int i)
    {
        if (crystalTips[i] == null)
            return false;
        // 先端と結晶は同じ順に並んでいる。欠けた結晶の先端からは走らせない。
        return i >= crystals.Count || crystals[i] == null || crystals[i].enabled;
    }

    int PickAliveTip(int nth)
    {
        for (int i = 0; i < crystalTips.Count; i++)
        {
            if (!IsTipAlive(i))
                continue;
            if (nth-- == 0)
                return i;
        }
        return -1;
    }

    Bounds ResolveVisualBounds()
    {
        Renderer[] renderers = (visualRoot != null ? visualRoot : transform).GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return new Bounds(transform.position + Vector3.up * 0.5f, Vector3.one);
        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);
        return b;
    }

#if UNITY_EDITOR
    /// <summary>ビルダーから呼ぶ。</summary>
    public void EditorAssign(ElementKind k, Transform visual, List<Renderer> crystalRenderers, List<Transform> tips, Light light, Collider col)
    {
        kind = k;
        visualRoot = visual;
        crystals = crystalRenderers;
        crystalTips = tips;
        glowLight = light;
        bodyCollider = col;
    }
#endif

    /// <summary>体力札に出す鉱石の名前。GameStrings の element.{kind}.ore → カタログの oreName → オブジェクト名。</summary>
    string ResolveOreName(ElementCatalog.Entry e)
    {
        if (GameStrings.TryGet("element." + kind.ToString().ToLowerInvariant() + ".ore", out string localized))
            return localized;
        return e == null || string.IsNullOrEmpty(e.oreName) ? name : e.oreName;
    }
}
