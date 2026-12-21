using UnityEngine;

/// <summary>
/// 見張りのヌメリ。体の下から粘液が垂れて床に跡を残し、突進・被弾・発見で飛び散る。
///
/// ねらいは2つ。<b>生き物のキモさ</b>と、<b>床の跡で「どこにいた／いる」が読めること</b>。
///
/// 演出物はシーン直下に作って本体を追いかける。本体の子にすると、灰化エフェクト
/// （GetComponentsInChildren&lt;Renderer&gt;）に拾われて一緒に溶かされる。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(130)]
public sealed class BeholderSlimeFx : MonoBehaviour
{
    [SerializeField] BeholderWatcherAI watcher;
    [SerializeField] Health health;
    [Tooltip("体の中心（Tilt）。飛び散る位置の基準。")]
    [SerializeField] Transform body;
    [Tooltip("目。発見の閃光の位置。空なら体の前。")]
    [SerializeField] Transform eye;

    [Header("見た目")]
    [SerializeField] Material dropletMaterial;
    [SerializeField] Material splatMaterial;
    [Tooltip("目の閃光（加算）。")]
    [SerializeField] Material flareMaterial;
    [SerializeField] Color slimeColor = new Color(0.42f, 0.5f, 0.14f, 0.95f);
    [SerializeField] Color flareColor = new Color(1f, 0.32f, 0.18f, 1f);
    [Tooltip("低空で突進したときに床から上げる土煙。")]
    [SerializeField] GameObject groundDustPrefab;
    [Tooltip("粒と床の跡が当たるレイヤー（床・壁）。")]
    [SerializeField] LayerMask collideWith = 1 | (1 << 11);

    [Header("垂れる")]
    [SerializeField, Min(0f)] float idleDripsPerSecond = 0.7f;
    [SerializeField, Min(0f)] float alertDripsPerSecond = 2f;
    [Tooltip("速さ 1 m/s あたりに増える量。速く動くほど撒き散らす。")]
    [SerializeField, Min(0f)] float dripsPerSpeed = 0.25f;
    [SerializeField] Vector2 dropletSize = new Vector2(0.07f, 0.16f);
    [SerializeField] Vector2 splatSize = new Vector2(0.35f, 0.85f);
    [SerializeField, Min(0.1f)] float splatLifetime = 2.8f;

    [Header("飛び散る")]
    [SerializeField, Min(0)] int discoverSpurt = 26;
    [SerializeField, Min(0)] int hurtSpurt = 12;
    [SerializeField, Min(0)] int dartSpurt = 9;
    [SerializeField, Min(0)] int landSpurt = 4;
    [SerializeField, Min(0)] int deathSpurt = 34;
    [Tooltip("この高さより低いときだけ、突進で土煙を上げる。")]
    [SerializeField, Min(0f)] float dustMaxHeight = 2.6f;
    [SerializeField, Min(0f)] float discoverFlareSize = 3.2f;

    ParticleSystem _drops;
    ParticleSystem _splats;
    ParticleSystem _flare;
    Transform _root;
    UnityEngine.AI.NavMeshAgent _agent;
    float _dripAccum;
    bool _dead;

    float BodyScale => Mathf.Max(0.3f, transform.lossyScale.x);

    void Awake()
    {
        if (watcher == null) watcher = GetComponent<BeholderWatcherAI>();
        if (health == null) health = GetComponent<Health>();
        _agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (body == null) body = transform;
        Build();
    }

    void OnEnable() => Hook(true);
    void OnDisable() => Hook(false);

    void OnDestroy()
    {
        // 床に残った跡が消えきるのを待ってから片づける。
        if (_root != null)
            Destroy(_root.gameObject, splatLifetime + 0.5f);
    }

    void Hook(bool on)
    {
        if (watcher == null)
            return;

        watcher.Discovered -= OnDiscovered;
        watcher.DartWindup -= OnWindup;
        watcher.DartLaunched -= OnDartLaunched;
        watcher.DartLanded -= OnDartLanded;
        watcher.Hurt -= OnHurt;
        if (!on)
            return;
        watcher.Discovered += OnDiscovered;
        watcher.DartWindup += OnWindup;
        watcher.DartLaunched += OnDartLaunched;
        watcher.DartLanded += OnDartLanded;
        watcher.Hurt += OnHurt;
    }

    // ------------------------------------------------------------------
    // 組み立て
    // ------------------------------------------------------------------

    void Build()
    {
        if (dropletMaterial == null)
        {
            enabled = false;
            return;
        }

        _root = new GameObject("WatcherSlimeFx(Runtime)").transform;

        // 粒: 垂れる・飛び散る。床に当たると跡を残して消える。
        _drops = NewSystem("Drops", _root);
        var main = _drops.main;
        main.loop = true;
        main.playOnAwake = true;
        main.startLifetime = 2.5f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(dropletSize.x, dropletSize.y);
        main.gravityModifier = 1.6f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 400;
        main.startColor = slimeColor;
        var emission = _drops.emission;
        emission.rateOverTime = 0f;
        var shape = _drops.shape;
        shape.enabled = false;

        var col = _drops.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.collidesWith = collideWith;
        col.bounce = 0f;
        col.dampen = 1f;
        col.lifetimeLoss = 1f;
        col.radiusScale = 0.5f;
        col.quality = ParticleSystemCollisionQuality.Medium;

        var dropRenderer = _drops.GetComponent<ParticleSystemRenderer>();
        dropRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        dropRenderer.velocityScale = 0.05f;
        dropRenderer.lengthScale = 1.3f;
        dropRenderer.sharedMaterial = dropletMaterial;
        dropRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        dropRenderer.receiveShadows = false;

        // 跡: 粒が床に当たった所に平たく広がり、ゆっくり消える。
        _splats = NewSystem("Splats", _drops.transform);
        var smain = _splats.main;
        smain.loop = true;
        smain.playOnAwake = true;
        smain.startLifetime = splatLifetime;
        smain.startSpeed = 0f;
        smain.startSize = new ParticleSystem.MinMaxCurve(splatSize.x, splatSize.y);
        smain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        smain.gravityModifier = 0f;
        smain.simulationSpace = ParticleSystemSimulationSpace.World;
        smain.maxParticles = 300;
        var semission = _splats.emission;
        semission.rateOverTime = 0f;
        semission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
        var sshape = _splats.shape;
        sshape.enabled = false;

        var sizeOverLife = _splats.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.35f), new Keyframe(0.08f, 1f), new Keyframe(1f, 1.08f)));

        var colorOverLife = _splats.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.75f, 0.75f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.6f), new GradientAlphaKey(0f, 1f) });
        colorOverLife.color = grad;

        var splatRenderer = _splats.GetComponent<ParticleSystemRenderer>();
        splatRenderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        splatRenderer.sharedMaterial = splatMaterial != null ? splatMaterial : dropletMaterial;
        splatRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        splatRenderer.receiveShadows = false;

        var sub = _drops.subEmitters;
        sub.enabled = true;
        sub.AddSubEmitter(_splats, ParticleSystemSubEmitterType.Collision, ParticleSystemSubEmitterProperties.InheritColor);

        // 目の閃光（発見）。
        if (flareMaterial != null)
        {
            _flare = NewSystem("EyeFlare", _root);
            var fmain = _flare.main;
            fmain.loop = true;
            fmain.playOnAwake = true;
            fmain.startLifetime = 0.32f;
            fmain.startSpeed = 0f;
            fmain.simulationSpace = ParticleSystemSimulationSpace.World;
            fmain.maxParticles = 8;
            var femission = _flare.emission;
            femission.rateOverTime = 0f;
            var fshape = _flare.shape;
            fshape.enabled = false;
            var fsize = _flare.sizeOverLifetime;
            fsize.enabled = true;
            fsize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.2f), new Keyframe(0.18f, 1f), new Keyframe(1f, 0f)));
            var fcolor = _flare.colorOverLifetime;
            fcolor.enabled = true;
            var fg = new Gradient();
            fg.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            fcolor.color = fg;
            var fr = _flare.GetComponent<ParticleSystemRenderer>();
            fr.renderMode = ParticleSystemRenderMode.Billboard;
            fr.sharedMaterial = flareMaterial;
            fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fr.receiveShadows = false;
        }

        _drops.Play(true);
        if (_flare != null) _flare.Play(true);
    }

    static ParticleSystem NewSystem(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        return ps;
    }

    // ------------------------------------------------------------------
    // 毎フレーム
    // ------------------------------------------------------------------

    void LateUpdate()
    {
        if (_drops == null || _dead)
            return;

        if (health != null && health.IsDead)
        {
            _dead = true;
            Spurt(Center(), Vector3.up, deathSpurt, 5f, 1f);
            return;
        }

        bool alert = watcher != null && watcher.Mode != BeholderWatcherAI.WatcherMode.Skim;
        float speed = 0f;
        if (_agent != null && _agent.isActiveAndEnabled)
        {
            Vector3 v = _agent.velocity;
            v.y = 0f;
            speed = v.magnitude;
        }

        float rate = (alert ? alertDripsPerSecond : idleDripsPerSecond) + speed * dripsPerSpeed;
        _dripAccum += rate * Time.deltaTime;
        while (_dripAccum >= 1f)
        {
            _dripAccum -= 1f;
            EmitDrip();
        }
    }

    Vector3 Center() => body != null ? body.position : transform.position + Vector3.up * 1.6f;

    /// <summary>体の真下（当たり判定の下端のすぐ外）。ここから出すと自分の体に当たらない。</summary>
    Vector3 Bottom()
    {
        Vector3 c = Center();
        float y = watcher != null ? watcher.BodyBottomWorldY - 0.03f : c.y - 1.6f;
        return new Vector3(c.x, y, c.z);
    }

    void EmitDrip()
    {
        Vector2 r = Random.insideUnitCircle * (0.45f * BodyScale);
        Vector3 pos = Bottom() + new Vector3(r.x, 0f, r.y);
        Vector3 vel = Random.insideUnitSphere * 0.25f;
        if (_agent != null && _agent.isActiveAndEnabled)
            vel += _agent.velocity * 0.3f;
        vel.y = Mathf.Min(vel.y, 0f);
        Emit(pos, vel, Random.Range(dropletSize.x, dropletSize.y));
    }

    void Spurt(Vector3 origin, Vector3 dir, int count, float speed, float spread)
    {
        if (_drops == null || count <= 0)
            return;
        Vector3 d = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.up;
        float s = BodyScale;
        for (int i = 0; i < count; i++)
        {
            Vector3 v = (d + Random.insideUnitSphere * spread).normalized * (speed * Random.Range(0.55f, 1.15f));
            v += Vector3.up * Random.Range(0.4f, 1.8f);
            Vector3 p = origin + Random.insideUnitSphere * (0.45f * s);
            Emit(p, v, Random.Range(dropletSize.x, dropletSize.y * 1.4f));
        }
    }

    void Emit(Vector3 pos, Vector3 vel, float size)
    {
        var ep = new ParticleSystem.EmitParams
        {
            position = pos,
            velocity = vel,
            startSize = size,
            startLifetime = 2.5f,
            startColor = slimeColor,
            applyShapeToPosition = false,
        };
        _drops.Emit(ep, 1);
    }

    void Flare(Vector3 pos, float size)
    {
        if (_flare == null)
            return;
        var ep = new ParticleSystem.EmitParams
        {
            position = pos,
            startSize = size,
            startLifetime = 0.32f,
            startColor = flareColor,
            applyShapeToPosition = false,
        };
        _flare.Emit(ep, 1);
    }

    void GroundDust(float scale)
    {
        if (groundDustPrefab == null || watcher == null)
            return;
        if (watcher.CurrentHoverOffset > dustMaxHeight)
            return;

        Vector3 c = Center();
        if (!Physics.Raycast(new Vector3(c.x, watcher.BodyBottomWorldY + 0.1f, c.z), Vector3.down,
                out RaycastHit hit, dustMaxHeight + 1f, collideWith, QueryTriggerInteraction.Ignore))
            return;

        GameObject dust = Instantiate(groundDustPrefab, hit.point + Vector3.up * 0.05f, Quaternion.identity);
        dust.transform.localScale *= scale;
        Destroy(dust, 2f);
    }

    // ------------------------------------------------------------------
    // 出来事
    // ------------------------------------------------------------------

    void OnDiscovered()
    {
        Spurt(Center(), Vector3.up, discoverSpurt, 5.5f, 0.9f);
        Vector3 eyePos = eye != null ? eye.position : Center() + transform.forward * (1.3f * BodyScale);
        Flare(eyePos, discoverFlareSize * BodyScale);
    }

    void OnWindup(Vector3 dir)
    {
        // 溜めで涎が垂れる。
        Spurt(Bottom(), Vector3.down - dir * 0.3f, 3, 1.2f, 0.5f);
    }

    void OnDartLaunched(Vector3 dir)
    {
        float s = BodyScale;
        Spurt(Center() - dir * (0.9f * s), -dir, dartSpurt, 4f, 0.55f);
        GroundDust(1.1f);
    }

    void OnDartLanded()
    {
        Spurt(Bottom(), Vector3.down, landSpurt, 1.4f, 0.9f);
    }

    void OnHurt(Vector3 dir, float amount)
    {
        // 斬られた側（撃ってきた側）へ噴く。
        float s = BodyScale;
        int n = Mathf.Clamp(Mathf.RoundToInt(hurtSpurt * Mathf.Clamp(amount / 10f, 0.5f, 1.8f)), 3, hurtSpurt * 2);
        Spurt(Center() - dir * (0.9f * s), -dir + Vector3.up * 0.35f, n, 4.5f, 0.6f);
    }
}
