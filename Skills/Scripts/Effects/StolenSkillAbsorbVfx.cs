using UnityEngine;

/// <summary>
/// 吸収奪取の「吸い取る」ワールド演出。
///
/// 敵の死亡灰（<c>EnemyAshDissolveEffect</c>）も粒子をプレイヤーへ吸わせているため、
/// そちらと見分けがつかないと「中断した」と「倒した」が同じ絵になってしまう。
/// 差別化は次の3点で付ける:
///
///   死亡 … 白灰・ゆっくり広がってから流れる・長い持続・体が溶けて沈む
///   奪取 … 金色・広がらず直線で来る・短いバースト・体は無傷
///
/// 時間はスケール依存（<see cref="Time.deltaTime"/>）。奪取直後は吸収スローが
/// 掛かっているので、スローに合わせて引き伸ばした方が読める。
/// </summary>
public static class StolenSkillAbsorbVfx
{
    /// <summary>粒の色。ホットバーの奪取ハイライトと揃えること。</summary>
    public static Color AbsorbColor { get; set; } = new(1f, 0.86f, 0.35f, 1f);

    /// <summary>
    /// 一度に出す粒の数。死亡灰（毎秒200）よりずっと少なくする。
    /// この演出は主役ではなく、敵の灰化（<see cref="EnemyDrainFlash"/>）の添え物。
    /// </summary>
    public static int BurstCount { get; set; } = 14;

    /// <summary>粒の寿命の下限・上限（秒）。</summary>
    public static Vector2 ParticleLifetime { get; set; } = new(0.35f, 0.6f);

    /// <summary>プレイヤーへの引き寄せの強さ。</summary>
    public static float AttractStrength { get; set; } = 26f;

    /// <summary>この距離まで来たら粒を消す（＝吸収）。</summary>
    public static float AbsorbDistance { get; set; } = 0.45f;

    /// <summary>敵の体の大きさに対する粒のサイズ比。</summary>
    public static float SizeMin { get; set; } = 0.055f;
    public static float SizeMax { get; set; } = 0.14f;

    /// <summary>
    /// 吸い込み先の、プレイヤー足元からの高さ（m）。
    /// 胸の高さにすると三人称ではプレイヤーの体に隠れて見えないため、頭より上へ抜く。
    /// </summary>
    public static float AbsorbHeight { get; set; } = 2.05f;

    /// <summary>吸い込み先をカメラ側へずらす距離（m）。プレイヤーのシルエットから前に出す。</summary>
    public static float AbsorbCameraOffset { get; set; } = 0.55f;

    /// <summary>地形やプレイヤーに隠れないよう、粒を最前面に描く。</summary>
    public static bool DrawOnTop { get; set; } = true;

    static Material _sharedMaterial;

    /// <summary>
    /// 吸い込み先。プレイヤーの頭上へ抜き、さらにカメラ側へ寄せる。
    /// 胸の位置に集めると三人称ではプレイヤーの体で隠れて何も見えない。
    /// 粒だけでなく「奪った弾そのもの」を吸わせる側からも使う。
    /// </summary>
    public static Vector3 ResolveAbsorbPoint(Transform player)
    {
        if (player == null)
            return Vector3.zero;

        Vector3 point = player.position + Vector3.up * AbsorbHeight;

        Camera cam = Camera.main;
        if (cam != null && AbsorbCameraOffset > 0f)
        {
            Vector3 toCamera = cam.transform.position - point;
            toCamera.y = 0f;
            if (toCamera.sqrMagnitude > 1e-4f)
                point += toCamera.normalized * AbsorbCameraOffset;
        }

        return point;
    }

    public static void Play(Transform dealer, Transform player)
    {
        if (dealer == null || player == null)
            return;

        if (!TryResolveBounds(dealer, out Bounds bounds))
            bounds = new Bounds(dealer.position + Vector3.up, Vector3.one);

        var host = new GameObject("StolenSkillAbsorbVfx");
        host.transform.position = bounds.center;

        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        Vector3 size = bounds.size;
        float sizeReference = Mathf.Max(size.y, size.magnitude * 0.45f, 0.75f);

        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.duration = 0.12f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(ParticleLifetime.x, ParticleLifetime.y);
        // 外へ飛ばさない。死亡灰の「一度広がってから流れる」と逆にする。
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            sizeReference * SizeMin,
            sizeReference * SizeMax);
        main.startColor = new ParticleSystem.MinMaxGradient(AbsorbColor);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, BurstCount * 2);
        main.gravityModifier = 0f;
        main.useUnscaledTime = false;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(1, BurstCount)) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(
            Mathf.Max(size.x * 0.8f, 0.3f),
            Mathf.Max(size.y * 0.8f, 0.4f),
            Mathf.Max(size.z * 0.8f, 0.3f));

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(AbsorbColor, 0f),
                new GradientColorKey(Color.Lerp(AbsorbColor, Color.white, 0.55f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.7f),
                new GradientAlphaKey(0f, 1f),
            });
        colorOverLifetime.color = gradient;

        // 引き寄せられるほど細く速く見えるよう、後半で縮める。
        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.EaseInOut(0f, 1f, 1f, 0.3f));

        ParticleSystemRenderer particleRenderer = host.GetComponent<ParticleSystemRenderer>();
        particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        particleRenderer.velocityScale = 0.045f;
        particleRenderer.lengthScale = 1.6f;
        particleRenderer.sharedMaterial = ResolveMaterial();

        var attractor = host.AddComponent<StolenSkillAbsorbAttractor>();
        attractor.Configure(player, AttractStrength, AbsorbDistance, AbsorbHeight, AbsorbCameraOffset);

        ps.Play(true);
        Object.Destroy(host, ParticleLifetime.y + 0.6f);
    }

    static bool TryResolveBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        bool has = false;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || r is ParticleSystemRenderer)
                continue;
            if (r.GetComponentInParent<Canvas>(true) != null)
                continue;

            if (!has)
            {
                bounds = r.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        return has;
    }

    static Material ResolveMaterial()
    {
        if (_sharedMaterial != null)
            return _sharedMaterial;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");

        _sharedMaterial = new Material(shader);
        // 丸い光の絵と加算。無いと引き伸ばし描画で不透明の細長い四角になる。手前に描く設定はこの後で上書きする。
        VfxSoftParticle.Configure(_sharedMaterial);

        if (DrawOnTop)
        {
            // 深度テストを無効化して、プレイヤーや地形の手前に必ず描く。
            // 0.5 秒で消える短い演出なので、壁抜けして見えても実害より視認性を優先する。
            if (_sharedMaterial.HasProperty("_ZTest"))
                _sharedMaterial.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            if (_sharedMaterial.HasProperty("_ZWrite"))
                _sharedMaterial.SetInt("_ZWrite", 0);

            _sharedMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay - 1;
        }

        return _sharedMaterial;
    }
}

/// <summary>
/// 粒をプレイヤーへ直線的に引き寄せ、届いたら消す。
/// 死亡灰の <c>AshPowderPlayerAttractor</c> と違い、外へ広がる猶予を持たない。
/// </summary>
[DisallowMultipleComponent]
sealed class StolenSkillAbsorbAttractor : MonoBehaviour
{
    ParticleSystem _system;
    ParticleSystem.Particle[] _buffer;
    Transform _target;
    float _attractStrength;
    float _absorbDistance;
    float _absorbHeight;
    float _cameraOffset;

    public void Configure(
        Transform target,
        float attractStrength,
        float absorbDistance,
        float absorbHeight,
        float cameraOffset)
    {
        _target = target;
        _attractStrength = attractStrength;
        _absorbDistance = absorbDistance;
        _absorbHeight = absorbHeight;
        _cameraOffset = cameraOffset;
        _system = GetComponent<ParticleSystem>();

        if (_system != null)
            _buffer = new ParticleSystem.Particle[Mathf.Max(16, _system.main.maxParticles)];
    }

    /// <summary>
    /// 吸い込み先。プレイヤーの頭上へ抜き、さらにカメラ側へ寄せる。
    /// 胸の位置に集めると三人称ではプレイヤーの体で隠れて何も見えない。
    /// </summary>
    Vector3 ResolveAbsorbPoint()
    {
        Vector3 point = _target.position + Vector3.up * _absorbHeight;

        Camera cam = Camera.main;
        if (cam != null && _cameraOffset > 0f)
        {
            Vector3 toCamera = cam.transform.position - point;
            toCamera.y = 0f;
            if (toCamera.sqrMagnitude > 1e-4f)
                point += toCamera.normalized * _cameraOffset;
        }

        return point;
    }

    void LateUpdate()
    {
        if (_system == null || _buffer == null || _target == null)
            return;

        int count = _system.GetParticles(_buffer);
        if (count <= 0)
            return;

        Vector3 absorbPoint = ResolveAbsorbPoint();
        float dt = Time.deltaTime;
        if (dt <= 1e-5f)
            return;

        for (int i = 0; i < count; i++)
        {
            ParticleSystem.Particle particle = _buffer[i];

            Vector3 toTarget = absorbPoint - particle.position;
            float distance = toTarget.magnitude;

            if (distance <= _absorbDistance)
            {
                particle.remainingLifetime = 0f;
                _buffer[i] = particle;
                continue;
            }

            // 近づくほど速くする。「吸い込まれた」に見せるための加速。
            float pull = Mathf.Lerp(16f, 4f, Mathf.Clamp01(distance / 10f));
            Vector3 desired = toTarget / distance * pull;
            particle.velocity = Vector3.Lerp(particle.velocity, desired, dt * _attractStrength);
            _buffer[i] = particle;
        }

        _system.SetParticles(_buffer, count);
    }
}
