using UnityEngine;

/// <summary>
/// 背丈を超える草に埋もれた宝箱の目印。
///
///  ・淡い光を脈打たせて、草の隙間から位置が漏れるようにする
///  ・上へ立ちのぼる粒子を出して、草の天端より上に手がかりを出す
///  ・ループ音を鳴らしっぱなしにして、距離で音量とこもり具合だけを動かす。
///    近づくと大きく、かつ高音が開く（<see cref="BuildAudio"/> に経緯）
///
/// 開封済みになったら全部止める。<see cref="WorldTreasureChest"/> と同じ
/// GameObject に付ける想定だが、無くても単体で動く。
/// </summary>
[DisallowMultipleComponent]
public sealed class WorldChestBeacon : MonoBehaviour
{
    [Header("光")]
    [SerializeField] bool createLight = true;
    [SerializeField] Color lightColor = new Color(1f, 0.82f, 0.45f);
    [SerializeField, Min(0f)] float lightIntensityMin = 1.1f;
    [SerializeField, Min(0f)] float lightIntensityMax = 2.6f;
    [SerializeField, Min(0.1f)] float lightRange = 6f;
    [SerializeField, Min(0.05f)] float pulseSpeed = 1.4f;
    [SerializeField] Vector3 lightLocalOffset = new Vector3(0f, 1.1f, 0f);

    [Header("粒子")]
    [SerializeField] bool createParticles = true;
    [Tooltip("草の天端より上まで昇らせる。草丈より少し高くする。")]
    [SerializeField, Min(0.5f)] float particleRiseHeight = 3.6f;
    [SerializeField, Min(0.1f)] float particleRate = 6f;
    [Tooltip("未設定なら URP の Particles/Unlit から実行時に作る。")]
    [SerializeField] Material particleMaterial;

    [Header("近接音")]
    [Tooltip("途切れずに鳴り続けるループ音。ワンショットを入れないこと。")]
    [SerializeField] AudioClip loopClip;
    [Tooltip("この距離まで近づくと聞こえ始める。")]
    [SerializeField, Min(0.5f)] float audibleRadius = 14f;
    [SerializeField, Range(0f, 1f)] float volumeFar = 0.15f;
    [SerializeField, Range(0f, 1f)] float volumeNear = 0.75f;

    [Tooltip("音量が目標値に追いつく速さ。小さいほどゆっくり滲む。")]
    [SerializeField, Min(0.1f)] float volumeLerpSpeed = 2.5f;

    [Tooltip("OFF(既定・2026-11-09): 初めて近づいたときに数秒だけ鳴らして止める（見つけた合図）。\n" +
             "ON: 近くにいる間ずっと鳴らす（前の動き。本人「フォートナイトの宝箱っぽい」）")]
    [SerializeField] bool continuousLoop = false;
    [SerializeField, Min(0.2f)] float discoveryChimeSeconds = 2.2f;
    float _discoveredAt = -1f;

    [Header("近接音 / こもり")]
    [Tooltip("遠いほど高音を削って『壁の向こう』にする。近づくと開く。")]
    [SerializeField] bool useLowPass = true;
    [SerializeField, Range(200f, 22000f)] float cutoffFar = 900f;
    [SerializeField, Range(200f, 22000f)] float cutoffNear = 22000f;

    WorldTreasureChest _chest;

    // レア度で色と強さを差し替える前の既定値。掛け算が累積しないよう最初の一回だけ控える
    bool _baseCaptured;
    float _baseIntensityMin, _baseIntensityMax, _baseRange, _baseParticleRate;
    Color _accent = Color.white;

    Light _light;
    ParticleSystem _particles;
    AudioSource _audio;
    AudioLowPassFilter _lowPass;
    Transform _player;
    float _volume;
    float _phase;
    bool _paused;
    bool _shuttingDown;

    /// <summary>
    /// レア度の色と目立ち具合を当てる。<see cref="ChestRarityVisual"/> から呼ばれる。
    /// Awake の前（エディタのプレビュー）でも後（生成直後）でも効くようにしてある。
    /// </summary>
    public void ApplyRarityTint(Color accent, float strength)
    {
        CaptureBase();

        _accent = accent;
        lightColor = accent;
        lightIntensityMin = _baseIntensityMin * strength;
        lightIntensityMax = _baseIntensityMax * strength;
        lightRange = _baseRange * Mathf.Lerp(1f, strength, 0.5f);
        particleRate = _baseParticleRate * strength;

        if (_light != null)
        {
            _light.color = lightColor;
            _light.range = lightRange;
        }

        if (_particles != null)
        {
            ParticleSystem.MainModule main = _particles.main;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(accent.r, accent.g, accent.b, 0.9f),
                new Color(accent.r * 0.9f, accent.g * 0.8f, accent.b * 0.7f, 0.6f));

            ParticleSystem.EmissionModule em = _particles.emission;
            em.rateOverTime = particleRate;
        }
    }

    void CaptureBase()
    {
        if (_baseCaptured) return;
        _baseCaptured = true;
        _baseIntensityMin = lightIntensityMin;
        _baseIntensityMax = lightIntensityMax;
        _baseRange = lightRange;
        _baseParticleRate = particleRate;
    }

    void Awake()
    {
        CaptureBase();
        _chest = GetComponent<WorldTreasureChest>();
        if (_accent == Color.white) _accent = lightColor;
        _phase = Random.value * 10f;   // 複数並んだときに明滅が揃わないように

        if (createLight) BuildLight();
        if (createParticles) BuildParticles();
        BuildAudio();
    }

    void BuildLight()
    {
        var go = new GameObject("BeaconLight");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = lightLocalOffset;

        _light = go.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = lightColor;
        _light.range = lightRange;
        _light.intensity = lightIntensityMin;
        _light.shadows = LightShadows.None;   // 草が大量にあるので影は落とさない
        _light.renderMode = LightRenderMode.ForcePixel;
    }

    void BuildParticles()
    {
        var go = new GameObject("BeaconParticles");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0.35f, 0f);

        _particles = go.AddComponent<ParticleSystem>();
        _particles.Stop();

        ParticleSystem.MainModule main = _particles.main;
        main.startLifetime = particleRiseHeight / 1.1f;
        main.startSpeed = 1.1f;
        main.startSize = 0.10f;
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(_accent.r, _accent.g, _accent.b, 0.9f),
            new Color(_accent.r * 0.9f, _accent.g * 0.8f, _accent.b * 0.7f, 0.6f));
        main.gravityModifier = -0.02f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 48;

        ParticleSystem.EmissionModule em = _particles.emission;
        em.rateOverTime = particleRate;

        ParticleSystem.ShapeModule shape = _particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 8f;
        shape.radius = 0.28f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        ParticleSystem.SizeOverLifetimeModule size = _particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Material mat = ResolveParticleMaterial();
        if (mat != null) renderer.material = mat;

        _particles.Play();
    }

    static Material _sharedParticleMaterial;

    /// <summary>
    /// Default-Particle.mat はビルトイン RP 専用で、このプロジェクト(URP)には存在しない。
    /// 参照するとロード失敗のエラーが出るので URP のパーティクルシェーダから作る。
    /// 1 つ作って全宝箱で共有する。
    /// </summary>
    Material ResolveParticleMaterial()
    {
        if (particleMaterial != null) return particleMaterial;
        return ResolveSharedParticleMaterial();
    }

    /// <summary>
    /// 加算合成の粒子マテリアル。1 つ作って使い回す。
    /// <see cref="ChestMouthGlow"/> も同じものを使うので公開してある。
    /// </summary>
    public static Material ResolveSharedParticleMaterial()
    {
        if (_sharedParticleMaterial != null) return _sharedParticleMaterial;

        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null)
        {
            Debug.LogWarning($"[{nameof(WorldChestBeacon)}] パーティクル用シェーダが見つからないので粒子を出さない。");
            return null;
        }

        var mat = new Material(sh) { name = "M_ChestBeaconParticle (runtime)" };

        // URP の Surface Options を Transparent / Additive に寄せる
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);   // 0=Opaque, 1=Transparent
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 1f);       // 0=Alpha, 1=Additive
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(1f, 0.85f, 0.5f, 1f));

        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");

        // テクスチャ無しだと四角いまま出るので、中心が明るく縁が消える丸を作って貼る
        Texture2D dot = BuildSoftDotTexture();
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", dot);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", dot);

        _sharedParticleMaterial = mat;
        return mat;
    }

    static Texture2D _softDot;

    /// <summary>中心 1.0 → 縁 0.0 の丸いアルファ。加算合成で柔らかい光点になる。</summary>
    static Texture2D BuildSoftDotTexture()
    {
        if (_softDot != null) return _softDot;

        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "T_ChestBeaconDot (runtime)",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var px = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a;                       // 縁をさらに落として滲ませる
                byte v = (byte)(a * 255f);
                px[y * size + x] = new Color32(255, 255, 255, v);
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);
        _softDot = tex;
        return tex;
    }

    /// <summary>
    /// ループ1本を鳴らしっぱなしにして、音量とローパスだけを距離で動かす。
    ///
    /// 以前はワンショットを 0.55〜1.9 秒間隔で再トリガしていたが、
    /// クリップ長 1.1 秒に対して間隔が短く、常に 2 発以上が重なっていた。
    /// さらに 1 発ごとにピッチを ±4% 振っていたため、重なった 2 発が最大 8% ずれ、
    /// 880Hz vs 950Hz ＝ 約 70Hz の唸りが出ていた。これが「不協和音」の正体。
    /// ループなら重ならないので、構造的に唸りが出ない。
    /// </summary>
    void BuildAudio()
    {
        _audio = gameObject.GetComponent<AudioSource>();
        if (_audio == null) _audio = gameObject.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfxIfUnset(_audio);

        _audio.clip = loopClip;
        _audio.playOnAwake = false;
        _audio.loop = true;
        _audio.pitch = 1f;              // 揺らさない。揺らすと唸りが戻る
        _audio.volume = 0f;
        _audio.spatialBlend = 1f;
        _audio.rolloffMode = AudioRolloffMode.Linear;
        _audio.minDistance = 2f;
        _audio.maxDistance = Mathf.Max(4f, audibleRadius);

        if (!useLowPass) return;

        _lowPass = gameObject.GetComponent<AudioLowPassFilter>();
        if (_lowPass == null) _lowPass = gameObject.AddComponent<AudioLowPassFilter>();
        _lowPass.cutoffFrequency = cutoffFar;
    }

    void Update()
    {
        if (IsFinished())
        {
            Shutdown();
            return;
        }

        float t = Time.time * pulseSpeed + _phase;
        float pulse01 = (Mathf.Sin(t) + 1f) * 0.5f;

        if (_light != null)
            _light.intensity = Mathf.Lerp(lightIntensityMin, lightIntensityMax, pulse01);

        TickProximityLoop();
    }

    void TickProximityLoop()
    {
        if (loopClip == null || _audio == null) return;

        if (_player == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            _player = go != null ? go.transform : null;
            if (_player == null) return;
        }

        Vector3 d = _player.position - transform.position;
        d.y = 0f;
        float dist = d.magnitude;

        // 圏外は音量 0 を目標にする。止めるのは完全に消えてから（切れる音を出さない）
        //
        // AudioSource 側の Linear ロールオフ(minDistance〜maxDistance)も同時に効くので、
        // 遠距離は二重に減衰する。意図的。これで「じわっと現れる」感じになる。
        float near01 = 1f - Mathf.Clamp01(dist / audibleRadius);
        float target = dist > audibleRadius ? 0f : Mathf.Lerp(volumeFar, volumeNear, near01);
        if (!continuousLoop)
        {
            if (_discoveredAt < 0f && dist <= audibleRadius * 0.75f)
                _discoveredAt = Time.time;
            target = _discoveredAt >= 0f && Time.time - _discoveredAt < discoveryChimeSeconds ? volumeNear * 0.8f : 0f;
        }

        _volume = Mathf.MoveTowards(_volume, target, volumeLerpSpeed * Time.deltaTime);
        _audio.volume = _volume;

        if (_volume > 0.0001f)
        {
            if (!_audio.isPlaying)
            {
                // Pause 後は UnPause で戻す。Play を呼ぶとループ位置が頭出しされる
                if (_paused) { _audio.UnPause(); _paused = false; }
                else _audio.Play();
            }
        }
        else if (_audio.isPlaying)
        {
            _audio.Pause();
            _paused = true;
        }

        if (_lowPass != null)
        {
            // 対数で補間する。周波数を線形に動かすと、耳には一気に開いたように聞こえる
            float f = Mathf.Exp(Mathf.Lerp(Mathf.Log(cutoffFar), Mathf.Log(cutoffNear), near01));
            _lowPass.cutoffFrequency = Mathf.MoveTowards(_lowPass.cutoffFrequency, f, 12000f * Time.deltaTime);
        }
    }

    bool IsFinished() => _chest != null && _chest.IsOpened;

    void Shutdown()
    {
        // Update から毎フレーム呼ばれる。フェード中に再入するとコルーチンが増え続ける
        if (_shuttingDown) return;
        _shuttingDown = true;

        if (_light != null) { Destroy(_light.gameObject); _light = null; }
        if (_particles != null)
        {
            _particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Destroy(_particles.gameObject, 4f);
            _particles = null;
        }

        // enabled = false にすると Update が止まる。ループ音は自分で消さないと鳴り続ける
        if (_audio != null && _audio.isPlaying)
        {
            StartCoroutine(CoFadeOutAndStop(0.8f));
            return;
        }

        enabled = false;
    }

    /// <summary>開封後にループを消す。ぶつ切りにすると開封の効果音を食う。</summary>
    System.Collections.IEnumerator CoFadeOutAndStop(float seconds)
    {
        float from = _audio.volume;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            _audio.volume = Mathf.Lerp(from, 0f, t / seconds);
            yield return null;
        }

        _audio.volume = 0f;
        _audio.Stop();
        _volume = 0f;
        enabled = false;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.82f, 0.45f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, audibleRadius);
    }
}
