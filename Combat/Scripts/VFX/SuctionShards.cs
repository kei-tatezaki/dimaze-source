using UnityEngine;

/// <summary>
/// <b>吸引シャード（SuctionShards）。</b>
///
/// 「そこに何かが在る」ではなく<b>「そこへ引きずり込まれている」</b>を描くための粒子。
/// 外の空間に湧いた細長い破片が、螺旋を描いて芯へ落ちて消える。
/// メッシュやシェーダは形を示せても、空間そのものが引かれていることは言えない ――
/// 外から芯へ落ちる物があって初めて、その場所に向きと勢いがあると読める。
///
/// <b>ドレインホール専用ではない。</b>吸い込み・重力井戸・魂の回収・詠唱の集束など、
/// 「一点へ集まる」演出なら同じ物で足りる。だから中身は
/// <see cref="DrainHoleParticles"/> から切り出してここに置いてある。
///
/// 素材を持たない ―― 粒の絵はコードで作った放射グラデーションのテクスチャ、
/// マテリアルは加算合成のアンリット。プロジェクトの他の演出と同じ方針。
///
/// <b>色は 1 を超える。</b>ダンジョンのブルームはしきい値 1.35 なので、
/// 1 以下の色で塗ると「光っているつもりで一度も滲まない」ことになる。
///
/// 使い方：
/// <code>
/// var s = SuctionShards.Settings.Default;
/// s.tint = myColor;
/// s.rate = 120;
/// var shards = SuctionShards.Attach(someTransform, s);
/// </code>
/// </summary>
[DisallowMultipleComponent]
public sealed class SuctionShards : MonoBehaviour
{
    /// <summary>
    /// 1粒の基準サイズ。<see cref="Settings.sizeMultiplier"/> はこれに掛かる。
    ///
    /// Stretch 描画なので見た目の長さは size × lengthScale + 速度 × velocityScale。
    /// つまりここを上げると<b>太さと長さが同時に伸びる</b> ―― 破片が大きくなる、で正しい。
    /// </summary>
    public const float BaseSizeMin = 0.08f;
    public const float BaseSizeMax = 0.28f;

    /// <summary>
    /// 湧く輪の基準半径。<b>芯の大きさ（<see cref="SetAnchor"/> の mouthScale）に掛かる。</b>
    /// mouthScale が「直径ぶんのスケール」なので、0.5 でちょうど縁。
    /// さらに <see cref="Settings.reachMultiplier"/> を掛けて外へ出す。
    /// </summary>
    public const float BaseRingRadius = 0.5f;
    public const float BaseRingThickness = 0.22f;

    /// <summary>
    /// 1フレームでこれ以上飛んだら「ワープした」とみなして飛行中の粒を消す。
    ///
    /// World 空間で走っているので、芯が一気に飛ぶと<b>飛ぶ前の位置から
    /// 飛んだ先へ向かう巨大な筋</b>が部屋を横断する ―― 詠唱の出だしで口が前へ
    /// 突き出す瞬間と、手から切り離す瞬間がこれに当たる。
    /// 走って移動する程度（10m/s ＝ 1フレーム 0.17m）では絶対に引っ掛からない値。
    /// </summary>
    const float TeleportDistance = 1.5f;

    /// <summary>見た目を決める全部。既定値は <see cref="Settings.Default"/>。</summary>
    [System.Serializable]
    public struct Settings
    {
        /// <summary>粒の色。glowIntensity と掛け合わせて HDR にする。</summary>
        public Color tint;

        /// <summary>ブルームに乗せるための倍率。1 を下回っても 1 に切り上げる。</summary>
        public float glowIntensity;

        /// <summary>毎秒何粒湧かせるか。</summary>
        public float rate;

        /// <summary>湧く輪を基準半径の何倍にするか。1 で口の縁ちょうど。</summary>
        public float reachMultiplier;

        /// <summary>1粒の大きさ倍率。1 で <see cref="BaseSizeMin"/>〜<see cref="BaseSizeMax"/>。</summary>
        public float sizeMultiplier;

        /// <summary>芯へ落ちる速さの倍率。1 で標準。</summary>
        public float pullMultiplier;

        /// <summary>芯のまわりを回る速さの倍率。1 で標準。0 にすると真っ直ぐ落ちる。</summary>
        public float spinMultiplier;

        /// <summary>同時に存在できる上限。大きくしすぎると描画が重くなる。</summary>
        public int maxParticles;

        public static Settings Default => new Settings
        {
            tint = new Color(0.62f, 0.26f, 1f, 1f),
            glowIntensity = 2f,
            rate = 120f,
            reachMultiplier = 1.15f,
            sizeMultiplier = 1f,
            pullMultiplier = 1f,
            spinMultiplier = 1f,
            maxParticles = 700,
        };
    }

    static Texture2D s_dotTexture;
    static Material s_material;

    ParticleSystem _system;
    ParticleSystem.EmissionModule _emission;
    ParticleSystem.MainModule _main;
    ParticleSystem.ShapeModule _shape;

    float _rate;
    float _reach = 1f;
    float _open = 1f;

    /// <summary>直前フレームの芯の位置。ワープ検知用。</summary>
    Vector3 _lastAnchor;
    bool _hasAnchor;

    /// <summary>粒子とトレイルに使う加算マテリアル。他の演出から共有してよい。</summary>
    public static Material SharedMaterial => EnsureMaterial();

    /// <summary>中身の ParticleSystem。細かく触りたいとき用。</summary>
    public ParticleSystem System => _system;

    /// <summary>まだ飛んでいる粒が残っているか。畳むタイミングの判定に使う。</summary>
    public bool IsAlive => _system != null && _system.IsAlive(true);

    /// <summary>親にぶら下げて生成する。位置と向きは親に従う。</summary>
    public static SuctionShards Attach(Transform parent, Settings settings)
    {
        if (parent == null)
            return null;

        var go = new GameObject("SuctionShards");
        go.transform.SetParent(parent, false);

        var shards = go.AddComponent<SuctionShards>();
        shards.Build(settings);
        return shards;
    }

    void Build(Settings s)
    {
        float sizeScale = Mathf.Max(0.01f, s.sizeMultiplier <= 0f ? 1f : s.sizeMultiplier);
        float reach = Mathf.Max(1f, s.reachMultiplier);
        float pull = s.pullMultiplier <= 0f ? 1f : s.pullMultiplier;
        float spin = s.spinMultiplier < 0f ? 1f : s.spinMultiplier;

        _system = gameObject.AddComponent<ParticleSystem>();

        // AddComponent した直後は再生状態なので、組み立て中は止めておく。
        _system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        _main = _system.main;
        _main.duration = 4f;
        _main.loop = true;
        // 遠くから落ちてくるので長めの寿命が要る。
        // 短いと道の途中で消えて、届く前に見失う。
        // 長すぎると、発生源が消えたあとも遠くで粒子が漂い続ける。
        _main.startLifetime = new ParticleSystem.MinMaxCurve(0.40f, 0.85f);
        _main.startSpeed = 0f;                       // 速度は下の軌道モジュールで作る
        _main.startSize = new ParticleSystem.MinMaxCurve(
            BaseSizeMin * sizeScale, BaseSizeMax * sizeScale);

        // <b>World。</b>Local だと発生源が前へ押し出されたとき粒子も丸ごと付いていき、
        // <b>空間に対して動いていない</b> ―― 吸っている証拠にならず、
        // ただ発生源の一部として光っているだけになる。
        // World にすると粒子は部屋に residence を持ち、口だけが動く。
        _main.simulationSpace = ParticleSystemSimulationSpace.World;
        _main.maxParticles = s.maxParticles > 0 ? s.maxParticles : 700;
        _main.playOnAwake = false;

        // 世界がスローでも粒子は実速度で回す。
        // ヒットストップが掛かる瞬間にスケール時間だと粒子まで止まって
        // 「吸い込まれている最中」が凍る。
        _main.useUnscaledTime = true;

        // <b>scalingMode は Hierarchy にしない。</b>
        // 親（渦の見た目）は口が育つとスケールされるので、Hierarchy にすると
        // 粒の大きさが口の成長に丸ごと引きずられ、育ちきった瞬間に画面が白飛びする。
        // 大きさは Settings.sizeMultiplier で明示的に決める。
        _main.scalingMode = ParticleSystemScalingMode.Local;

        // 明るさは色に持たせる。1 を超えないとブルームに乗らない。
        Color hdr = s.tint * Mathf.Max(1f, s.glowIntensity);
        hdr.a = 1f;
        _main.startColor = new ParticleSystem.MinMaxGradient(hdr * 0.55f, hdr);

        // <b>発生源が動くぶんを粒に持たせる。</b>
        // World 空間なので、これが無いと走った瞬間に粒が空中へ置き去りになり、
        // <b>通ってきた道に光る破片の轍が残る</b>。
        // Current にすると既に飛んでいる粒も芯の移動に付いてくるので、
        // 「部屋に対して落ちている」感触は保ったまま、轍だけが消える。
        _main.emitterVelocityMode = ParticleSystemEmitterVelocityMode.Transform;
        var inherit = _system.inheritVelocity;
        inherit.enabled = true;
        inherit.mode = ParticleSystemInheritVelocityMode.Current;
        inherit.curve = new ParticleSystem.MinMaxCurve(0.85f);

        _rate = Mathf.Max(0f, s.rate);
        _emission = _system.emission;
        _emission.rateOverTime = _rate;

        // <b>芯の外から湧かせる。</b>
        // 芯の真上で生まれて真上で消えると、既に光っている物の中で光っているだけになり、
        // 「吸っている」ではなく「発生源の一部」にしか見えない。
        // 部屋の側から引きずり込まれてくる絵にするには、外に湧く必要がある。
        //
        // 実寸は <see cref="SetAnchor"/> が芯の大きさを渡してきたときに決まる。
        // ここでは芯の大きさ 1 として置いておく。
        _reach = reach;
        _shape = _system.shape;
        _shape.enabled = true;
        _shape.shapeType = ParticleSystemShapeType.Donut;
        _shape.radius = BaseRingRadius * reach;
        _shape.donutRadius = BaseRingThickness * reach;
        _shape.radiusThickness = 1f;

        // ここが吸い込みの本体。
        // 半径方向にマイナス（内へ）＋ 前方軸まわりの周回で、螺旋を描いて芯へ落ちる。
        var vel = _system.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.radial = new ParticleSystem.MinMaxCurve(-1.6f * pull, -0.7f * pull);

        // orbitalX / Y / Z は<b>3軸とも同じモード</b>でなければならない。
        // Z だけ MinMaxCurve(min, max)（TwoConstants）にすると、
        // 触っていない X / Y は既定の Constant のままなので不一致になり、
        // "Particle Orbital Velocity curves must all be in the same mode" で落ちる。
        // 使わない軸も 0〜0 の TwoConstants で明示して揃える。
        vel.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.orbitalZ = new ParticleSystem.MinMaxCurve(1.2f * spin, 2.6f * spin);

        // 遠くから来る粒は、近づくほど速くなる（本物の吸い込みと同じ）。
        // 等速で寄ってくると、引かれているのではなく「移動している」に見える。
        vel.radialMultiplier = 1f;
        vel.speedModifier = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f), new Keyframe(0.7f, 1.4f), new Keyframe(1f, 2.6f)));

        var limit = _system.limitVelocityOverLifetime;
        limit.enabled = false;

        // 落ちながら小さくなる。消える瞬間が「飲まれた」になる。
        var size = _system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.15f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0f)));

        var color = _system.colorOverLifetime;
        color.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
        color.color = new ParticleSystem.MinMaxGradient(grad);

        // 螺旋に沿った筋。<b>粒ではなく尾が回転の速さを語る。</b>
        // 点だけだと、速く回っているのか遅いのかが画面から読めない。
        var trails = _system.trails;
        trails.enabled = !DisableTrails;
        trails.mode = ParticleSystemTrailMode.PerParticle;
        // 粒が大きくなるほど尾も太くなる（sizeAffectsWidth）ので、
        // 大きい設定では本数を減らさないと画面が白く潰れる。
        trails.ratio = Mathf.Clamp(0.55f / sizeScale, 0.15f, 0.8f);
        trails.lifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.42f);
        trails.dieWithParticles = true;
        trails.sizeAffectsWidth = true;
        trails.inheritParticleColor = true;
        trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(1f, 0f)));
        trails.colorOverTrail = new ParticleSystem.MinMaxGradient(BuildFadeGradient());

        var renderer = GetComponent<ParticleSystemRenderer>();

        // <b>点ではなく筋にする。</b>
        // 丸い点は「魔法のキラキラ」の記号で、どんな技に付けても同じ顔になる。
        // 速度方向へ伸ばすと「引きずられている物質」に見え、
        // 速い粒ほど長く伸びるので、勢いがそのまま絵に出る。
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.12f;
        renderer.lengthScale = 1.6f;
        renderer.cameraVelocityScale = 0f;

        renderer.sharedMaterial = EnsureMaterial();
        renderer.trailMaterial = EnsureMaterial();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        _system.Play();
    }

    /// <summary>
    /// 吸い込む芯を、毎フレーム置き直す。
    ///
    /// <b>親子で繋がない。</b>吸い込みの中心は「渦のメッシュの原点」ではなく
    /// <b>口そのもの</b>で、この2つは同じ場所に無い ―― メッシュの原点は
    /// 手と口の中点にあるので、子にすると<b>渦から離れた宙で粒が湧く</b>。
    /// 呼び出し側が知っている口の位置をそのまま渡してもらう。
    /// </summary>
    /// <param name="mouthScale">
    /// 口の直径ぶんのスケール。輪の実寸はこれに
    /// <see cref="BaseRingRadius"/> × reachMultiplier を掛けた値になる ――
    /// つまり<b>口が育てば輪も一緒に広がる</b>。固定値にすると、
    /// 育ちきった口の内側で湧いて内側で消え、吸っている絵にならない。
    /// </param>
    public void SetAnchor(Vector3 position, Quaternion rotation, float mouthScale)
    {
        if (_system == null)
            return;

        // <b>ワープしたら飛行中の粒を捨てる。</b>
        // 残すと、居た場所から新しい場所へ向かう筋が部屋を横切る ――
        // 「渦から離れた場所にいきなり大きいのが湧く」の正体。
        if (_hasAnchor && (position - _lastAnchor).sqrMagnitude
            > TeleportDistance * TeleportDistance)
        {
            _system.Clear(true);
        }

        _lastAnchor = position;
        _hasAnchor = true;
        transform.SetPositionAndRotation(position, rotation);

        float scale = Mathf.Max(0.01f, mouthScale);
        _shape.radius = BaseRingRadius * scale * _reach;
        _shape.donutRadius = BaseRingThickness * scale * _reach;
    }

    /// <summary>
    /// 口の開き具合（0〜1）。<b>閉じたら湧く量も 0 になる。</b>
    ///
    /// これが無いと、口が畳まれて絵から消えたあとも同じ量で湧き続け、
    /// 「何も無い場所から破片が出ている」になる。
    /// </summary>
    public void SetOpenAmount(float open01)
    {
        _open = Mathf.Clamp01(open01);
        if (_system != null)
            _emission.rateOverTime = _rate * _open;
    }

    /// <summary>まとめて湧かせる（飲み込んだ瞬間など）。</summary>
    public void Emit(int count)
    {
        if (_system != null && count > 0)
            _system.Emit(count);
    }

    /// <summary>湧かせるのをやめる。既に出ている粒子は最後まで落ちきる。</summary>
    public void StopEmitting()
    {
        if (_system != null)
            _emission.rateOverTime = 0f;
    }

    /// <summary>止めたあと、また湧かせ始める。</summary>
    public void ResumeEmitting()
    {
        if (_system != null)
            _emission.rateOverTime = _rate * _open;
    }

    /// <summary>湧く量を差し替える。以後の <see cref="ResumeEmitting"/> もこの値になる。</summary>
    public void SetRate(float rate)
    {
        _rate = Mathf.Max(0f, rate);
        if (_system != null)
            _emission.rateOverTime = _rate * _open;
    }

    /// <summary>
    /// 湧くのをやめて、飛んでいる粒が落ちきったら自分を消す。
    ///
    /// <b>親ごと Destroy しない。</b>渦のメッシュを消した瞬間に粒まで一緒に消えると、
    /// 落ちている途中の破片が空中でぷつりと途切れる ――
    /// 「飲まれた」ではなく「描画が切れた」に見える。
    /// 湧きだけ止めて、最後の一粒が芯に落ちるまで待ってから畳む。
    /// </summary>
    public void StopAndDestroyWhenEmpty()
    {
        StopEmitting();

        if (_system == null)
        {
            Destroy(gameObject);
            return;
        }

        _system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        _dying = true;
        // 寿命の上限（0.85s）＋ 尾（0.42s）に余裕を足した打ち切り。
        // IsAlive が何かの拍子に false にならなくても、ここで必ず畳まれる。
        _dieDeadline = Time.unscaledTime + 2f;
    }

    bool _dying;
    float _dieDeadline;

    void Update()
    {
        if (!_dying)
            return;

        if (Time.unscaledTime >= _dieDeadline || _system == null || !_system.IsAlive(true))
            Destroy(gameObject);
    }

    /// <summary>両端で消えるフェード。粒子と尾で共用。</summary>
    public static Gradient BuildFadeGradient()
    {
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.85f, 0.5f),
                new GradientAlphaKey(0f, 1f),
            });
        return grad;
    }

    /// <summary>
    /// 外から差し替える粒の材質（null なら下の手作りの点）。2026-10-08 追加。
    /// 手作りの点を Stretch で伸ばし、さらに平たい尾（Trails）を付けると、画面では「安っぽい長方形」に見えた（自分）。
    /// 両端が細く抜ける筋の材質（Cartoon FX の stretch trait blur add）に差し替え、尾を切る。
    /// 設定は DrainHoleMouthVisual（Player）の Awake から。
    /// </summary>
    public static Material MaterialOverride;

    /// <summary>true なら尾（Trails）を出さない。MaterialOverride と一緒に使う。</summary>
    public static bool DisableTrails;

    static Material EnsureMaterial()
    {
        if (MaterialOverride != null)
            return MaterialOverride;
        if (s_material != null)
            return s_material;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Particles/Standard Unlit")
            ?? Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            return null;

        s_material = new Material(shader) { name = "SuctionShardMat" };
        s_material.SetTexture("_BaseMap", EnsureDotTexture());
        s_material.mainTexture = EnsureDotTexture();

        // 加算合成。粒子は光なので、背景を隠さずに足すだけにする。
        s_material.SetFloat("_Surface", 1f);
        s_material.SetFloat("_Blend", 1f);      // Additive
        s_material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        s_material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
        s_material.SetInt("_ZWrite", 0);
        s_material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        s_material.EnableKeyword("_ALPHAPREMULTIPLY_ON");
        s_material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return s_material;
    }

    /// <summary>粒1つの絵。中心が濃く外へ抜ける放射グラデーション。</summary>
    static Texture2D EnsureDotTexture()
    {
        if (s_dotTexture != null)
            return s_dotTexture;

        const int size = 32;
        s_dotTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "SuctionShardDot",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half;
                float dy = (y + 0.5f - half) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);

                // 縁で完全に 0 にしないと、四角い粒の輪郭が出る。
                float a = Mathf.Clamp01(1f - d);
                a = a * a * a;

                byte v = (byte)(a * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, v);
            }
        }

        s_dotTexture.SetPixels32(pixels);
        s_dotTexture.Apply(false, false);
        return s_dotTexture;
    }
}
