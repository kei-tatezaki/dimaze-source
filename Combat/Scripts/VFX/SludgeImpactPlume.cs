using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// ヘドロが叩きつけられた場所に立つ、着弾の本体。
///
/// <b>「重い」は大きさではなく層の数で出る ―― ただし小さいと層が重ならない。</b>
/// 今までの着弾は「0.16秒の膨らみ + 飛沫 + 平らな染み1枚」で、
/// 起きた瞬間しか画面に出ていなかった。重い物が落ちた場所には、
/// 落ちたあと<b>数拍のあいだ何かが続く</b>。その数拍を作るのがこれ。
///
/// 層と担当：
///   <b>衝撃波の輪</b>（0〜0.3秒）―― 床を這って外へ抜ける。「叩きつけられた」を言う。
///     上へ広がると爆発になるので、<b>必ず床に沿わせる</b>。
///   <b>灯り</b>（0〜0.3秒）―― 一瞬だけ床と周りの敵を染める。
///     光る物を置くのではなく<b>周りを照らす</b>と、着弾が「場所」を持つ。
///   <b>黒い煙</b>（0〜0.9秒）―― 溜まりの縁に湧いて外へ流れる。
///     <b>丸い輪郭を壊すのがこれの仕事。</b>縁がぼけないと、床に貼った円盤に見える。
///   <b>霧の柱</b>（0〜0.8秒）―― 中心から立ち上る。溜まりが「まだ熱を持っている」と言う。
///     縦の動きは横に広がる層と混ざらないので、密度を上げても濁らない。
///   <b>泡</b>（0.1〜0.9秒）―― 溜まりから浮いて弾ける。液体で、しかも粘っていると言う。
///
/// <b>全部 1 秒で畳む。</b>
/// 見た目が活動しているのに入っても何も起きない場所は、予告として嘘になる ――
/// ヘドロの着弾に持続ダメージは無いので、活動する層は素早く引き、
/// あとは静かな染みだけ残す。染みは「そこが汚れた」としか言わないので嘘にならない。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeImpactPlume : MonoBehaviour
{
    /// <summary>
    /// 着弾点に立てる。呼び出し元（弾）はこの直後に消えてよい ――
    /// これは世界に切り離して置かれる。
    /// </summary>
    /// <param name="point">着弾点。</param>
    /// <param name="normal">床の法線。輪と溜まりをこの面に沿わせる。</param>
    /// <param name="poolDiameter">溜まりの直径（m）。ここから他の層の寸法を全部作る。</param>
    public static void Play(
        Vector3 point,
        Vector3 normal,
        float poolDiameter,
        Color skin,
        Color bile,
        Color rim,
        int mistCount,
        int smokeCount,
        int bubbleCount,
        bool castLight)
    {
        var go = new GameObject("SludgeImpactPlume");
        go.transform.position = point;

        var plume = go.AddComponent<SludgeImpactPlume>();
        plume.Build(point, normal, poolDiameter, skin, bile, rim,
            mistCount, smokeCount, bubbleCount, castLight);
    }

    float _dieAt;

    void Build(
        Vector3 point, Vector3 normal, float poolDiameter,
        Color skin, Color bile, Color rim,
        int mistCount, int smokeCount, int bubbleCount, bool castLight)
    {
        float r = poolDiameter * 0.5f;
        _dieAt = Time.time + 1.6f;

        SpawnShockRing(point, normal, poolDiameter, rim);

        if (castLight)
            SpawnFlashLight(point, normal, poolDiameter, rim);

        // 黒い煙は縁に湧かせる。中心に置くと霧と重なって、ただ暗くなるだけになる。
        for (int i = 0; i < smokeCount; i++)
            SpawnEdgeSmoke(point, normal, r, i, smokeCount, bile);

        for (int i = 0; i < mistCount; i++)
            SpawnRisingMist(point, normal, r, skin, rim);

        for (int i = 0; i < bubbleCount; i++)
            SpawnBubble(point, normal, r, skin, bile, rim);
    }

    void Update()
    {
        // 中身は各自で消えるので、器だけ後始末する。
        if (Time.time >= _dieAt && transform.childCount == 0)
            Destroy(gameObject);
    }

    // ── 層ごとの組み立て ───────────────────────────

    /// <summary>
    /// 床を這って外へ抜ける輪。<b>薄く、速く、一度だけ。</b>
    /// ゆっくり広がると「広がっていく沼」になり、叩きつけられた瞬間の話でなくなる。
    /// </summary>
    void SpawnShockRing(Vector3 point, Vector3 normal, float poolDiameter, Color rim)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "SludgeShockRing";
        SludgeGlobVfx.DisableColliders(quad);
        quad.transform.SetParent(transform, true);

        // Quad の面は +Z。床に伏せるには +Z を法線へ合わせる。
        quad.transform.SetPositionAndRotation(
            point + normal * 0.03f,
            Quaternion.AngleAxis(Random.value * 360f, normal)
                * Quaternion.FromToRotation(Vector3.forward, normal));

        var renderer = quad.GetComponent<Renderer>();
        Material mat = SludgeVfxTextures.BuildUnlitMaterial(
            new Color(rim.r, rim.g, rim.b, 0.85f), 1.9f, SludgeVfxTextures.RingTexture);
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        var grow = quad.AddComponent<SludgeFlatRing>();
        grow.Begin(mat, poolDiameter * 0.35f, poolDiameter * 1.7f, 0.3f);
    }

    /// <summary>
    /// 一瞬の灯り。<b>光る物を置くのではなく、周りを照らす。</b>
    /// 床と近くの敵が色を受けて初めて、着弾が画面の中で「場所」になる。
    /// </summary>
    void SpawnFlashLight(Vector3 point, Vector3 normal, float poolDiameter, Color rim)
    {
        var go = new GameObject("SludgeImpactLight");
        go.transform.SetParent(transform, true);
        go.transform.position = point + normal * (poolDiameter * 0.35f);

        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = rim;
        light.range = Mathf.Max(1.5f, poolDiameter * 2.6f);
        light.intensity = 0f;
        light.shadows = LightShadows.None;

        go.AddComponent<SludgeLightFlash>().Begin(light, poolDiameter * 3.2f, 0.3f);
    }

    /// <summary>
    /// 縁の黒い煙。<b>丸い輪郭を壊すのが仕事。</b>
    /// 溜まりの縁がくっきりしていると、床に貼った円盤にしか見えない。
    /// 外へ流れながら膨らんで消えると、縁がどこにあるか分からなくなる ――
    /// 分からないほうが、汚れとしては正しい。
    /// </summary>
    void SpawnEdgeSmoke(Vector3 point, Vector3 normal, float r, int index, int count, Color bile)
    {
        // 等間隔に置いてから角度を散らす。完全なランダムだと縁が偏って、
        // 煙の無い側が「切り取られた円弧」として見えてしまう。
        float angle = (index + Random.Range(-0.35f, 0.35f)) / Mathf.Max(1, count) * Mathf.PI * 2f;
        Vector3 tangent = Vector3.Cross(normal, Vector3.forward);
        if (tangent.sqrMagnitude < 1e-4f)
            tangent = Vector3.Cross(normal, Vector3.right);
        tangent.Normalize();
        Vector3 bitangent = Vector3.Cross(normal, tangent);

        Vector3 outward = (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)).normalized;
        Vector3 spawn = point + outward * (r * Random.Range(0.55f, 0.95f)) + normal * (r * 0.12f);

        // 黒煙は暗く、彩度も低く。ここが明るいと霧と混ざって、
        // ただ全体が明るい塊になる ―― 暗い層があるから明るい層が立つ。
        var color = new Color(bile.r * 0.22f, bile.g * 0.2f, bile.b * 0.18f, 0.62f);
        Material mat = SludgeVfxTextures.BuildUnlitMaterial(color, 1f, SludgeVfxTextures.PuffTexture);

        var puff = SludgeBillboard.Create("SludgeEdgeSmoke", spawn, mat, transform);
        puff.Begin(
            fromSize: r * Random.Range(0.5f, 0.8f),
            toSize: r * Random.Range(1.5f, 2.3f),
            velocity: outward * Random.Range(0.7f, 1.5f) + normal * Random.Range(0.15f, 0.5f),
            drag: 2.6f,
            lifeSeconds: Random.Range(0.55f, 0.95f),
            spinDegreesPerSecond: Random.Range(-70f, 70f));
    }

    /// <summary>
    /// 中心から立ち上る霧。
    /// <b>縦の動きは、横へ広がる層と喧嘩しない。</b>
    /// 輪も煙も飛沫も外向きなので、上向きの層を足すぶんには密度が上がっても濁らない。
    /// </summary>
    void SpawnRisingMist(Vector3 point, Vector3 normal, float r, Color skin, Color rim)
    {
        Vector2 disc = Random.insideUnitCircle * (r * 0.55f);
        Vector3 tangent = Vector3.Cross(normal, Vector3.forward);
        if (tangent.sqrMagnitude < 1e-4f)
            tangent = Vector3.Cross(normal, Vector3.right);
        tangent.Normalize();
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        Vector3 spawn = point + tangent * disc.x + bitangent * disc.y + normal * (r * 0.1f);

        // 明るいほうの色で、<b>ブルームのしきい値 1.35 を確実に越えさせる</b>。
        // 越えないと滲まず、柱ではなく「薄い板が重なっているだけ」に見える。
        var color = Color.Lerp(skin, rim, 0.65f);
        color.a = 0.5f;
        Material mat = SludgeVfxTextures.BuildUnlitMaterial(color, 2.1f, SludgeVfxTextures.PuffTexture);

        var puff = SludgeBillboard.Create("SludgeMist", spawn, mat, transform);
        puff.Begin(
            fromSize: r * Random.Range(0.45f, 0.75f),
            toSize: r * Random.Range(1.1f, 1.7f),
            velocity: normal * Random.Range(1.5f, 2.8f) + Random.insideUnitSphere * 0.25f,
            drag: 1.7f,
            lifeSeconds: Random.Range(0.45f, 0.8f),
            spinDegreesPerSecond: Random.Range(-40f, 40f));
    }

    /// <summary>
    /// 溜まりから浮いて弾ける泡。
    /// 霧は「気体が出ている」までしか言わないが、泡は<b>液体があってそこから出ている</b>と言う。
    /// 数は少なくてよい ―― 多いと炭酸になる。
    /// </summary>
    void SpawnBubble(Vector3 point, Vector3 normal, float r, Color skin, Color bile, Color rim)
    {
        Vector2 disc = Random.insideUnitCircle * (r * 0.7f);
        Vector3 tangent = Vector3.Cross(normal, Vector3.forward);
        if (tangent.sqrMagnitude < 1e-4f)
            tangent = Vector3.Cross(normal, Vector3.right);
        tangent.Normalize();
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        Vector3 spawn = point + tangent * disc.x + bitangent * disc.y;

        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "SludgeBubble";
        SludgeGlobVfx.DisableColliders(ball);
        ball.transform.SetParent(transform, true);
        ball.transform.position = spawn;

        var renderer = ball.GetComponent<Renderer>();

        // 塊と同じシェーダを使う。着弾で出る泡が別の質感だと、
        // 「同じ物から出てきた」が崩れる。
        var color = skin;
        color.a = 0.72f;
        Material mat = SludgeGlobVfx.BuildGooMaterial(
            color, bile, rim, 1.1f, opaque: false, crawl: 0.07f);
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        ball.AddComponent<SludgeBubble>().Begin(
            mat,
            size: r * Random.Range(0.14f, 0.3f),
            rise: normal * Random.Range(0.5f, 1.3f),
            delaySeconds: Random.Range(0.05f, 0.4f),
            lifeSeconds: Random.Range(0.3f, 0.6f));
    }
}

// ══════════════════════════════════════════════════════
//  部品
// ══════════════════════════════════════════════════════

/// <summary>
/// カメラを向く柔らかい板。煙と霧はこれ1枚で作る。
///
/// <b>球で煙は作れない。</b>
/// 球は輪郭が硬いので、いくつ重ねても「粒の集まり」にしかならない。
/// 縁がぼけた板をカメラへ向けて重ねたときだけ、境目の無い体積として見える。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeBillboard : MonoBehaviour
{
    Material _material;
    Vector3 _velocity;
    float _drag;
    float _from;
    float _to;
    float _life;
    float _bornAt;
    float _startAlpha;
    float _spin;
    float _roll;
    Camera _camera;

    public static SludgeBillboard Create(string label, Vector3 position, Material mat, Transform parent)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = label;
        SludgeGlobVfx.DisableColliders(quad);
        quad.transform.SetParent(parent, true);
        quad.transform.position = position;

        var renderer = quad.GetComponent<Renderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var billboard = quad.AddComponent<SludgeBillboard>();
        billboard._material = mat;
        return billboard;
    }

    public void Begin(
        float fromSize, float toSize, Vector3 velocity, float drag,
        float lifeSeconds, float spinDegreesPerSecond)
    {
        _from = fromSize;
        _to = toSize;
        _velocity = velocity;
        _drag = drag;
        _life = Mathf.Max(0.05f, lifeSeconds);
        _bornAt = Time.time;
        _spin = spinDegreesPerSecond;
        _roll = Random.value * 360f;

        if (_material != null && _material.HasProperty("_BaseColor"))
            _startAlpha = _material.GetColor("_BaseColor").a;

        transform.localScale = Vector3.one * _from;
    }

    void LateUpdate()
    {
        float u = (Time.time - _bornAt) / _life;
        if (u >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        // 減速しながら流れる。等速で飛ぶと「投げられた板」に見える ――
        // 煙は出た瞬間が一番速く、すぐ空気に負ける。
        _velocity = Vector3.Lerp(_velocity, Vector3.zero, Mathf.Clamp01(_drag * Time.deltaTime));
        transform.position += _velocity * Time.deltaTime;

        // 出だしに一気に膨らみ、あとはゆっくり。等速で膨らむと風船になる。
        float eased = 1f - Mathf.Pow(1f - u, 2.4f);
        transform.localScale = Vector3.one * Mathf.Lerp(_from, _to, eased);

        _roll += _spin * Time.deltaTime;

        // MainCamera タグが付いていない構成でも板が寝ないように、順に探す。
        // ここで諦めると、板が world +Z を向いたまま並んで「床に落ちた紙」になる。
        if (_camera == null)
            _camera = Camera.main != null ? Camera.main : Camera.current;
        if (_camera == null && Camera.allCamerasCount > 0)
            _camera = Camera.allCameras[0];

        if (_camera != null)
        {
            // Quad の面は +Z。カメラの前方向へ揃えると、画面と平行になる。
            transform.rotation = Quaternion.LookRotation(_camera.transform.forward, _camera.transform.up)
                * Quaternion.Euler(0f, 0f, _roll);
        }

        // 消え際だけでなく出だしも薄い。いきなり最大の濃さで現れると、
        // 湧いたのではなく「貼られた」ように見える。
        float fadeIn = Mathf.Clamp01(u / 0.15f);
        float fadeOut = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - u) / 0.55f));

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");
            c.a = _startAlpha * fadeIn * fadeOut;
            _material.SetColor("_BaseColor", c);
        }
    }

    void OnDestroy()
    {
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>床を這って外へ抜ける輪。広がりきる前に消える。</summary>
[DisallowMultipleComponent]
public sealed class SludgeFlatRing : MonoBehaviour
{
    Material _material;
    float _from;
    float _to;
    float _life;
    float _bornAt;
    float _startAlpha;

    public void Begin(Material material, float fromSize, float toSize, float lifeSeconds)
    {
        _material = material;
        _from = fromSize;
        _to = toSize;
        _life = Mathf.Max(0.03f, lifeSeconds);
        _bornAt = Time.time;

        if (_material != null && _material.HasProperty("_BaseColor"))
            _startAlpha = _material.GetColor("_BaseColor").a;

        transform.localScale = Vector3.one * _from;
    }

    void Update()
    {
        float u = (Time.time - _bornAt) / _life;
        if (u >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        // 出だしが一番速い。減速して止まるように見せると、
        // 「押し出された」ではなく「弾き出された」になる。
        float eased = 1f - Mathf.Pow(1f - u, 3f);
        transform.localScale = Vector3.one * Mathf.Lerp(_from, _to, eased);

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");

            // 広がるほど薄く。最後まで濃いと、輪が「残った」ように見えて抜けない。
            c.a = _startAlpha * (1f - eased);
            _material.SetColor("_BaseColor", c);
        }
    }

    void OnDestroy()
    {
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>一瞬だけ周りを染める灯り。</summary>
[DisallowMultipleComponent]
public sealed class SludgeLightFlash : MonoBehaviour
{
    Light _light;
    float _peak;
    float _life;
    float _bornAt;

    public void Begin(Light light, float peakIntensity, float lifeSeconds)
    {
        _light = light;
        _peak = peakIntensity;
        _life = Mathf.Max(0.03f, lifeSeconds);
        _bornAt = Time.time;
    }

    void Update()
    {
        float u = (Time.time - _bornAt) / _life;
        if (u >= 1f || _light == null)
        {
            Destroy(gameObject);
            return;
        }

        // 立ち上がりは 2 フレーム、あとは落ちるだけ。
        // 山なりにすると「点いた照明」になって、弾けた感じが消える。
        float attack = Mathf.Clamp01(u / 0.08f);
        float decay = 1f - Mathf.SmoothStep(0f, 1f, u);
        _light.intensity = _peak * attack * decay;
    }
}

/// <summary>溜まりから浮いて弾ける泡。膨らみきった瞬間に消える。</summary>
[DisallowMultipleComponent]
public sealed class SludgeBubble : MonoBehaviour
{
    Material _material;
    Vector3 _rise;
    float _size;
    float _delay;
    float _life;
    float _bornAt;
    float _startAlpha;
    float _wobblePhase;

    public void Begin(Material material, float size, Vector3 rise, float delaySeconds, float lifeSeconds)
    {
        _material = material;
        _size = size;
        _rise = rise;
        _delay = delaySeconds;
        _life = Mathf.Max(0.05f, lifeSeconds);
        _bornAt = Time.time;
        _wobblePhase = Random.value * 20f;

        if (_material != null && _material.HasProperty("_BaseColor"))
            _startAlpha = _material.GetColor("_BaseColor").a;

        // 湧くまでは畳んでおく。全部が同時に出ると「並んだ飾り」になる。
        transform.localScale = Vector3.zero;
    }

    void Update()
    {
        float age = Time.time - _bornAt;
        if (age < _delay)
            return;

        float u = (age - _delay) / _life;
        if (u >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        transform.position += _rise * Time.deltaTime;

        // 膨らむ → 最後に一瞬つぶれて消える（＝弾ける）。
        // 縮んで消えると「しぼんだ」になり、弾けたことにならない。
        float swell = Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.75f)));
        float pop = u > 0.88f ? Mathf.Lerp(1.25f, 0.1f, (u - 0.88f) / 0.12f) : 1f;

        // 浮きながら少し形が崩れる。真球のまま昇ると、粒が上がっているだけに見える。
        float w = 1f + 0.13f * Mathf.Sin(age * 11f + _wobblePhase);
        transform.localScale = new Vector3(_size * swell * pop * w, _size * swell * pop / w, _size * swell * pop);

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");
            c.a = _startAlpha * Mathf.Clamp01((1f - u) / 0.25f);
            _material.SetColor("_BaseColor", c);
        }
    }

    void OnDestroy()
    {
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>
/// 着弾で使う板テクスチャとマテリアル。
/// <b>1枚ずつ作って全員で使い回す</b> ―― 着弾のたびに作ると戦闘中に確実に漏れる。
/// </summary>
public static class SludgeVfxTextures
{
    static Texture2D s_puff;
    static Texture2D s_ring;

    /// <summary>
    /// 煙・霧用のふわっとした板。
    /// <b>ただの放射グラデーションにしない。</b>
    /// 綺麗な円のぼかしは、重ねても「ぼけた円が並んでいる」ままで体積にならない。
    /// 縁を角度ごとに崩し、内側にもむらを入れて初めて、境目が消える。
    /// </summary>
    public static Texture2D PuffTexture
    {
        get
        {
            if (s_puff != null)
                return s_puff;

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "T_SludgePuff",
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float angle = Mathf.Atan2(dy, dx);

                    // 縁を角度で崩す。真円は自然界に無いので、円であること自体が記号になる。
                    float lobes =
                        0.16f * Mathf.Sin(angle * 3f + 1.7f)
                        + 0.09f * Mathf.Sin(angle * 6f - 2.3f)
                        + 0.05f * Mathf.Sin(angle * 11f + 0.6f);

                    float edge = 0.86f + lobes;
                    float a = Mathf.Clamp01(1f - Mathf.InverseLerp(0f, edge, r));

                    // 中心へ寄せる。均一に濃いと、煙ではなく円盤になる。
                    a = a * a;

                    // 内側のむら。これが無いと、重ねたとき濃さが階段状に見える。
                    float n = Mathf.PerlinNoise((x + 0.5f) / size * 5.5f, (y + 0.5f) / size * 5.5f);
                    a *= Mathf.Lerp(0.55f, 1f, n);

                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            s_puff = tex;
            return tex;
        }
    }

    /// <summary>
    /// 衝撃波用の輪。外へ行くほど薄く、内側は一気に抜く。
    /// 太い輪は「広がる円盤」に見えるので、細く保つ。
    /// </summary>
    public static Texture2D RingTexture
    {
        get
        {
            if (s_ring != null)
                return s_ring;

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "T_SludgeRing",
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float angle = Mathf.Atan2(dy, dx);

                    float wobble = 0.05f * Mathf.Sin(angle * 4f + 0.9f)
                        + 0.03f * Mathf.Sin(angle * 7f - 1.8f);

                    // 半径 0.82 あたりに細い帯を1本。内も外も落とす。
                    float center = 0.82f + wobble;
                    float a = Mathf.Clamp01(1f - Mathf.Abs(r - center) / 0.16f);
                    a = Mathf.SmoothStep(0f, 1f, a);

                    // 外側だけもう一段落とす。内側は飛沫と重なるので残してよい。
                    if (r > 1f)
                        a = 0f;

                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            s_ring = tex;
            return tex;
        }
    }

    /// <summary>
    /// 板用の発光しない／する半透明マテリアル。
    /// 陰影を受けると煙が暗い側で消えるので、<b>Unlit で組む</b>。
    /// </summary>
    public static Material BuildUnlitMaterial(Color color, float gain, Texture2D texture)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Sprites/Default");

        var mat = new Material(shader);

        // Unlit には _EmissionColor が無いので、色そのものを 1 より上へ振って滲ませる。
        float g = Mathf.Max(0f, gain);
        var tinted = new Color(color.r * g, color.g * g, color.b * g, color.a);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", tinted);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", tinted);
        if (texture != null)
        {
            if (mat.HasProperty("_BaseMap"))
                mat.SetTexture("_BaseMap", texture);
            if (mat.HasProperty("_MainTex"))
                mat.SetTexture("_MainTex", texture);
        }

        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetFloat("_AlphaClip", 0f);
        mat.SetFloat("_Cull", (float)CullMode.Off);   // 板を裏から見ても消えないように
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.renderQueue = (int)RenderQueue.Transparent;

        return mat;
    }
}
