using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// ヘドロの塊の見た目。練っている間も飛んでいる間も、これ1枚で担当する。
///
/// <b>球1つでは「弾」にしか見えない。</b>
/// 粘液として読ませるのに要るのは解像度ではなく、次の3つ。
///
///   <b>形が一定でないこと</b> ―― 剛体の球は、どれだけ色を変えても硬い物に見える。
///     軸ごとに違う周期で伸び縮みさせると、表面張力で保たれている液体になる。
///   <b>垂れること</b> ―― 飛びながら雫を落とす。落ちた雫が重力に従うと、
///     本体にも重さがあることが伝わる。塊だけを見せても質量は出ない。
///   <b>層があること</b> ―― 中の芯が明るく、外の膜が半透明。
///     単色だと厚みが読めず、塗った球になる。
///
/// <b>さらに「嘔吐物」まで持っていくのに要るのが次の4つ。</b>
/// 上の3つは「粘液」までしか言わない ―― 綺麗な粘液は、まだ魔法の弾でいられる。
///
///   <b>光らないこと</b> ―― 自発光する物は汚物に見えない。汚物は光を<b>返す</b>。
///     だから発光は縁だけに限る（<see cref="rimGain"/>）。縁を残すのは視認性のためで、
///     暗いダンジョンに飛んでくる予告物なので輪郭が消えると避けられない。
///   <b>均質でないこと</b> ―― <see cref="lumpCount"/>。混ざりきっていない粒が
///     膜の下に浮いて、時々表面から突き出る。<b>きもさはほぼこれで決まる。</b>
///   <b>糸を引くこと</b> ―― <see cref="strandCount"/>。落ちる雫は「液体」を言うが、
///     ぶら下がって伸びて切れる糸は「粘る液体」を言う。粘度の記号。
///   <b>脈が乱れること</b> ―― 規則正しい脈動は<b>生き物として美しくなってしまう</b>。
///     時々「ぐぶっ」と一拍だけ歪む（<see cref="spasmAmount"/>）と、不快になる。
///
/// 全部を手続きで組むのは、アセットが無い状態でも技として成立させるため。
/// 本番の見た目ができたら <see cref="EnemyRangedProjectile.ConfigureVisualPrefab"/> 側に
/// 差し替えればよく、そのときこのコンポーネントは外してよい。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeGlobVfx : ProjectileImpactVfx
{
    [Header("色")]
    [Tooltip("外側の膜の色。ヘドロなので彩度を落とした黄緑〜黄土。")]
    [SerializeField] Color skinColor = new(0.28f, 0.33f, 0.11f, 0.86f);

    [Tooltip("中の芯の色。膜より明るく、やや黄に寄せると毒に見える。")]
    [SerializeField] Color coreColor = new(0.46f, 0.52f, 0.15f, 1f);

    [Tooltip("斑（まだら）の色。混ざりきっていない胆汁のつもりなので、黄土〜茶。\n\n"
        + "<b>緑一色にしないこと。</b>単色の緑は「毒々しい魔法」であって、"
        + "吐いた物には見えない。汚物が汚物に見えるのは、色が<b>複数混ざりかけている</b>から。")]
    [SerializeField] Color bileColor = new(0.30f, 0.20f, 0.05f, 1f);

    [Tooltip("縁の発光色。ここだけは彩度を残す ―― 暗い場所で輪郭を読ませる担当。")]
    [SerializeField] Color rimColor = new(0.60f, 0.86f, 0.20f, 1f);

    [Tooltip("外から渡された色を、どれだけ濁らせるか。\n\n"
        + "呼び出し側（ゴロツキ／プレイヤー）は『緑のヘドロ』としか言ってこないので、"
        + "鮮やかな緑がそのまま来る。<b>彩度が高いままだと魔法の弾</b>なので、"
        + "ここで受けてから濁らせる。0 で言われた色のまま、1 で完全に濁った土色。")]
    [SerializeField, Range(0f, 1f)] float muddiness = 0.55f;

    [Tooltip("<b>縁</b>の発光の強さ。面の中は光らせない ―― 中まで光ると自発光体になり、"
        + "汚物ではなく魔法の弾に戻る。\n\n"
        + "ダンジョンのブルームはしきい値 1.35 なので、"
        + "1 のままだと「光っているつもりで一度も滲まない」。")]
    [SerializeField, Range(0f, 8f)] float rimGain = 1.7f;

    [Header("大きさ")]
    [Tooltip("塊の直径（m）。1 で 1m。外から毎フレーム上書きされる場合はそちらが優先。")]
    [SerializeField, Min(0.02f)] float diameter = 0.5f;

    [Header("うねり")]
    [Tooltip("軸ごとの伸び縮みの量。0 で完全な球（＝硬い弾）。")]
    [SerializeField, Range(0f, 0.6f)] float wobbleAmount = 0.24f;

    [Tooltip("うねりの速さ。上げすぎると沸騰しているように見える。")]
    [SerializeField, Range(0.1f, 12f)] float wobbleSpeed = 3.4f;

    [Tooltip("大きなうねりに重ねる細かい震え。\n\n"
        + "大きい波だけだと「ゆっくり呼吸する球」で、落ち着いて見える。"
        + "細かい震えが乗ると、表面張力がぎりぎりで保たれている感じになる。")]
    [SerializeField, Range(0f, 1f)] float tremorAmount = 0.38f;

    [Tooltip("進行方向へ引き伸ばす量。速く飛ぶほど伸びる。\n\n"
        + "落下の終わりで一番伸びるので、「重い物が落ちてきた」が形で伝わる。")]
    [SerializeField, Range(0f, 1f)] float stretchWithSpeed = 0.35f;

    [Tooltip("引き伸ばしが最大になる速さ（m/s）。")]
    [SerializeField, Min(1f)] float stretchReferenceSpeed = 14f;

    [Header("痙攣")]
    [Tooltip("時々ひと拍だけ大きく歪む量。0 で無効。\n\n"
        + "<b>規則正しい脈動は生き物として美しくなってしまう。</b>"
        + "拍が乱れて初めて、制御されていない物＝不快な物として読まれる。\n\n"
        + "溜め中（止まっている間）は、これが『えずき』として一番大きく出る。")]
    [SerializeField, Range(0f, 1.2f)] float spasmAmount = 0.55f;

    [Tooltip("痙攣の間隔（秒）。この幅の中でランダムに起きる。")]
    [SerializeField] Vector2 spasmIntervalRange = new(0.42f, 1.15f);

    [Header("塊（未消化物）")]
    [Tooltip("膜の下に浮かべる粒の数。0 で無し。\n\n"
        + "<b>きもさの本体はここ。</b>均質な塊は「塗った球」で、中身のある物には読まれない。"
        + "膜越しに透けて、時々表面から突き出る粒があるだけで、内臓の話になる。")]
    [SerializeField, Range(0, 10)] int lumpCount = 5;

    [Tooltip("粒の大きさ（本体の直径に対する比）の中央値。")]
    [SerializeField, Range(0.05f, 0.45f)] float lumpScale = 0.23f;

    [Tooltip("粒が塊の中をさまよう速さ（度/秒）。速いと沸騰して見える。")]
    [SerializeField, Range(0f, 90f)] float lumpDriftDegreesPerSecond = 16f;

    [Header("糸")]
    [Tooltip("同時にぶら下がる糸の本数。0 で無し。\n\n"
        + "落ちる雫は『液体』しか言わない。<b>ぶら下がって伸びて切れる糸</b>が"
        + "『粘る液体』を言う ―― 粘度の記号はこちら。\n\n"
        + "溜め中（顔の前で練っている間）に一番効く。今まであの数秒は"
        + "『滑らかに膨らむ無音の球』で、画面上いちばん退屈だった。")]
    [SerializeField, Range(0, 4)] int strandCount = 2;

    [Tooltip("糸が切れるまでの長さ（本体の直径に対する比）。")]
    [SerializeField, Range(0.3f, 4f)] float strandLength = 1.35f;

    [Tooltip("糸が伸びきるまでの秒数。長いほど粘って見える。")]
    [SerializeField, Range(0.15f, 3f)] float strandGrowSeconds = 0.85f;

    [Header("雫")]
    [Tooltip("ON: 飛びながら雫を落とす。<b>質量を伝えるのはほぼこれ。</b>")]
    [SerializeField] bool dripWhileFlying = true;

    [Tooltip("雫を落とす間隔（秒）。短くしすぎると霧になって粘りが消える。")]
    [SerializeField, Range(0.02f, 1f)] float dripInterval = 0.075f;

    [Tooltip("雫の大きさ（本体に対する比）。")]
    [SerializeField, Range(0.05f, 0.6f)] float dripScale = 0.24f;

    [Tooltip("雫が消えるまでの秒数。")]
    [SerializeField, Range(0.1f, 3f)] float dripLifeSeconds = 0.8f;

    [Header("着弾")]
    [Tooltip("着弾まわりの寸法をまとめて掛ける倍率。\n\n"
        + "<b>「着弾が軽い」の大半は大きさの問題。</b>"
        + "層をいくら足しても、弾と同じくらいの大きさに収まっていると"
        + "「弾が消えた」以上のことを言わない。落ちた物より<b>明らかに広い範囲</b>が"
        + "汚れて初めて、重い物が来たと読まれる。\n\n"
        + "飛沫・染み・輪・霧・灯り、全部にかかる。")]
    [SerializeField, Range(0.3f, 4f)] float impactScale = 1f;

    [Tooltip("弾けて飛び散る雫の数。")]
    [SerializeField, Range(0, 48)] int splashCount = 24;

    [Tooltip("飛び散る速さ（m/s）。")]
    [SerializeField, Range(0.5f, 14f)] float splashSpeed = 5.8f;

    [Tooltip("床に残る染みの直径（m）。0 で染みを出さない。")]
    [SerializeField, Range(0f, 6f)] float splatDiameter = 2.4f;

    [Tooltip("染みが消えるまでの秒数。\n\n"
        + "<b>短いと汚れではなく閃光になる。</b>すぐ消える物は"
        + "「そこで何かが起きた」までしか言えず、"
        + "「そこが汚れた」を言うには戦闘の何手かぶん残っている必要がある。"
        + "長く出したぶんは、ほぼ全部を最後の3割で一気に薄める。")]
    [SerializeField, Range(0.2f, 30f)] float splatLifeSeconds = 9f;

    [Tooltip("ON: 飛び散った雫も、着地した場所に小さな染みを残す。\n\n"
        + "本体の染み1枚だけだと輪郭が丸のままで「置かれた絵」に見える。"
        + "周りに小さいのが散って初めて、飛び散って付いた汚れになる。")]
    [SerializeField] bool leavesStain = true;

    [Header("弾ける瞬間")]
    [Tooltip("ON: 潰れた瞬間に一度だけ膨らんで消える。\n\n"
        + "飛沫と染みだけだと「落ちて汚れた」までしか言えず、"
        + "<b>潰れた瞬間そのもの</b>が画面に出ない。目が最初に捉えるのはこの層。")]
    [SerializeField] bool burstFlash = true;

    [Tooltip("どこまで膨らむか（本体の直径に対する比）。")]
    [SerializeField, Range(1f, 8f)] float burstScale = 3.4f;

    [Tooltip("膨らんで消えるまでの秒数。長いと『弾けた』ではなく『広がった』になる。")]
    [SerializeField, Range(0.03f, 0.5f)] float burstSeconds = 0.16f;

    [Header("着弾の余韻")]
    [Tooltip("中心から立ち上る霧の枚数。0 で無し。\n\n"
        + "<b>縦の層。</b>輪も煙も飛沫も外向きなので、上向きの層は喧嘩せず、"
        + "足すぶんだけ素直に密度が上がる。")]
    [SerializeField, Range(0, 16)] int mistCount = 7;

    [Tooltip("溜まりの縁に湧く黒い煙の枚数。0 で無し。\n\n"
        + "<b>丸い輪郭を壊すのが仕事。</b>縁がくっきりしていると、"
        + "床に貼った円盤にしか見えない。")]
    [SerializeField, Range(0, 20)] int edgeSmokeCount = 9;

    [Tooltip("溜まりから浮いて弾ける泡の数。0 で無し。\n\n"
        + "霧は『気体が出ている』までしか言わないが、泡は"
        + "<b>液体があってそこから出ている</b>と言う。多いと炭酸になるので少なめに。")]
    [SerializeField, Range(0, 12)] int bubbleCount = 5;

    [Tooltip("ON: 着弾の一瞬だけ、周りを照らす灯りを出す。\n\n"
        + "光る物を置くのではなく<b>周りを照らす</b>と、"
        + "床と近くの敵が色を受けて、着弾が画面の中で『場所』を持つ。")]
    [SerializeField] bool impactCastsLight = true;

    /// <summary>膜の下を漂う粒1つぶん。</summary>
    struct Lump
    {
        public Transform Body;
        public Vector3 Direction;    // 中心からどちらへ寄っているか（単位ベクトル）
        public Vector3 DriftAxis;    // その向きが回る軸
        public float Radius;         // 表面までの何割の位置に居るか
        public float Size;           // 直径に対する比
        public float BreathPhase;
    }

    Transform _skin;
    Transform _core;
    Material _skinMaterial;
    Material _coreMaterial;
    readonly List<Lump> _lumps = new();
    readonly List<SludgeStrand> _strands = new();
    Vector3 _lastPosition;
    Vector3 _velocity;
    float _nextDripAt;
    float _nextSpasmAt;
    float _spasmStartedAt = -99f;
    float _spasmStrength;
    int _spasmAxis;
    float _phase;
    bool _built;

    /// <summary>いまの直径。糸から参照する。</summary>
    public float Diameter => diameter;

    /// <summary>止まっている＝顔の前で練っている最中かどうか。</summary>
    public bool IsIdle => _velocity.sqrMagnitude < 0.36f;

    /// <summary>
    /// 外から大きさを与える。溜め中は毎フレーム変わるので、そのための口。
    /// </summary>
    public void SetDiameter(float meters)
    {
        diameter = Mathf.Max(0.02f, meters);
    }

    /// <summary>
    /// 着弾まわりの寸法をまとめて掛ける倍率を、外から差し替える。
    ///
    /// 体格の違う個体（ゴロツキ主など）が撃ったとき、玉と判定だけ大きくして
    /// 着弾が元の大きさのままだと、<b>大きい物が小さく潰れる</b>ことになって
    /// 重さが消える。飛沫・染み・輪・霧・灯り、全部にこの倍率が掛かる。
    /// </summary>
    public void SetImpactScale(float multiplier)
    {
        impactScale = Mathf.Clamp(multiplier, 0.05f, 12f);
    }

    /// <summary>
    /// 色を差し替える。奪った側と敵側で色を変えたいときに使う。
    ///
    /// <b>言われた色をそのまま使わない。</b>
    /// 呼び出し側は「緑のヘドロ」としか言ってこないので鮮やかな緑が来るが、
    /// 彩度の高い緑は毒々しい魔法であって、吐いた物ではない。
    /// <see cref="muddiness"/> で受けてから濁らせ、斑の色をそこから作る。
    /// </summary>
    public void SetColors(Color skin, Color core)
    {
        skinColor = Muddy(skin, muddiness);
        coreColor = Muddy(core, muddiness * 0.8f);

        // 斑は本体より暗く、緑から黄土へ振る。同系色のままだと斑が斑に見えない。
        bileColor = Color.Lerp(
            new Color(coreColor.r * 0.9f, coreColor.g * 0.55f, coreColor.b * 0.35f, 1f),
            new Color(0.30f, 0.20f, 0.05f, 1f),
            0.55f);

        // 縁だけは彩度を戻す。ここが暗所での輪郭を担当するので、濁らせると読めなくなる。
        rimColor = new Color(
            Mathf.Clamp01(core.r * 0.8f + 0.12f),
            Mathf.Clamp01(core.g * 1.05f + 0.1f),
            Mathf.Clamp01(core.b * 0.7f),
            1f);

        RefreshMaterials();
    }

    /// <summary>
    /// 彩度を落として土色へ寄せ、明るさに天井をかける。
    ///
    /// <b>天井が要る理由。</b>
    /// 呼び出し側から来る色は明度が 0.85 前後ある（＝ほぼ白）。
    /// 発光を切ったあと、反射だけでその明るさを出す物は<b>白いプラスチック</b>に見える ――
    /// 汚物が汚物に見えるのは、光を返しきらずに<b>いくらか飲み込む</b>から。
    /// 彩度だけ落として明度をそのままにすると、濁った色の綺麗な球になる。
    /// </summary>
    static Color Muddy(Color c, float amount)
    {
        float luma = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;

        // 灰へ寄せてから、わずかに黄土を足す。純粋な灰にすると「汚れ」ではなく「煙」になる。
        var gray = new Color(luma * 1.08f, luma * 1.0f, luma * 0.66f, c.a);
        Color result = Color.Lerp(c, gray, amount);

        // 明るさの天井。amount が上がるほど暗いほうへ引く。
        float ceiling = Mathf.Lerp(1f, 0.55f, amount);
        float peak = Mathf.Max(result.r, Mathf.Max(result.g, result.b));
        if (peak > ceiling && peak > 1e-4f)
            result *= ceiling / peak;

        result.a = c.a;
        return result;
    }

    void RefreshMaterials()
    {
        if (_skinMaterial != null)
            ApplyGooColor(_skinMaterial, skinColor, bileColor, rimColor, rimGain * 0.85f);
        if (_coreMaterial != null)
            ApplyGooColor(_coreMaterial, coreColor, bileColor, rimColor, rimGain * 0.35f);

        foreach (Lump lump in _lumps)
        {
            if (lump.Body == null)
                continue;
            var renderer = lump.Body.GetComponent<Renderer>();
            if (renderer != null)
                ApplyGooColor(renderer.sharedMaterial, LumpColor(), bileColor, rimColor, rimGain * 0.2f);
        }
    }

    /// <summary>粒の色。芯より暗く胆汁寄り ―― 膜越しに「別の物が混ざっている」と読ませる。</summary>
    Color LumpColor() => Color.Lerp(coreColor, bileColor, 0.68f);

    void Awake()
    {
        Build();
        _lastPosition = transform.position;

        // 個体ごとに位相をずらす。揃っていると、複数の塊が同じ拍で脈打って
        // 「同じアニメーションを再生している複製」に見える。
        _phase = Random.value * 100f;
        _nextSpasmAt = Time.time + Random.Range(spasmIntervalRange.x, spasmIntervalRange.y);
    }

    void Build()
    {
        if (_built)
            return;
        _built = true;

        _core = CreateBall("SludgeCore", coreColor, rimGain * 0.35f, opaque: true).transform;
        _core.SetParent(transform, false);

        _skin = CreateBall("SludgeSkin", skinColor, rimGain * 0.85f, opaque: false).transform;
        _skin.SetParent(transform, false);

        _coreMaterial = _core.GetComponent<Renderer>().sharedMaterial;
        _skinMaterial = _skin.GetComponent<Renderer>().sharedMaterial;

        BuildLumps();
    }

    /// <summary>
    /// 膜の下に粒を仕込む。
    ///
    /// <b>芯より外・膜より内</b>に置くのが要点。芯の中では見えず、膜の外では
    /// ただの別オブジェクトになる。半分ほどは膜から少し突き出す位置に置いて、
    /// 表面がでこぼこしているように見せる。
    /// </summary>
    void BuildLumps()
    {
        for (int i = 0; i < lumpCount; i++)
        {
            GameObject body = CreateBall("SludgeLump", LumpColor(), rimGain * 0.2f, opaque: true);
            body.transform.SetParent(transform, false);

            _lumps.Add(new Lump
            {
                Body = body.transform,
                Direction = Random.onUnitSphere,
                DriftAxis = Random.onUnitSphere,
                Radius = Random.Range(0.55f, 0.92f),
                Size = lumpScale * Random.Range(0.6f, 1.45f),
                BreathPhase = Random.value * 20f,
            });
        }
    }

    void LateUpdate()
    {
        Vector3 position = transform.position;

        // 速度は自前で測る。弾の種類（敵用／プレイヤー用）で速度の持ち方が違うので、
        // 相手に合わせるより位置の差分を見るほうが1つで済む。
        if (Time.deltaTime > 1e-5f)
            _velocity = (position - _lastPosition) / Time.deltaTime;
        _lastPosition = position;

        float t = Time.time * wobbleSpeed + _phase;

        // 軸ごとに違う周期。同じ周期だと球のまま大きさが変わるだけで、うねりに見えない。
        var wobble = new Vector3(
            1f + wobbleAmount * Mathf.Sin(t),
            1f + wobbleAmount * Mathf.Sin(t * 1.31f + 2.1f),
            1f + wobbleAmount * Mathf.Sin(t * 0.83f + 4.7f));

        // 大きな波に細かい震えを重ねる。周期を無理数比にしておくと拍が揃わず、
        // 「同じ動きの繰り返し」として見破られない。
        if (tremorAmount > 0.001f)
        {
            float tremor = wobbleAmount * tremorAmount;
            wobble.x += tremor * Mathf.Sin(t * 4.73f + 1.3f);
            wobble.y += tremor * Mathf.Sin(t * 6.11f + 5.2f);
            wobble.z += tremor * Mathf.Sin(t * 5.29f + 3.9f);
        }

        wobble += EvaluateSpasm();

        // 体積をだいたい保つ。保たないと膨らむ瞬間だけ塊が急に大きく見えて、
        // 脈動ではなく「拡大縮小」として読まれる。
        wobble.x = Mathf.Max(0.2f, wobble.x);
        wobble.y = Mathf.Max(0.2f, wobble.y);
        wobble.z = Mathf.Max(0.2f, wobble.z);
        float volume = wobble.x * wobble.y * wobble.z;
        if (volume > 1e-4f)
            wobble /= Mathf.Pow(volume, 1f / 3f);

        float speed = _velocity.magnitude;
        float stretch = 1f;
        if (stretchWithSpeed > 0.001f && speed > 0.05f)
        {
            stretch = 1f + stretchWithSpeed * Mathf.Clamp01(speed / stretchReferenceSpeed);

            // 進行方向へ長い軸を向ける。向きを合わせないと、伸びが横向きに出て
            // 「潰れた餅」になる。
            transform.rotation = Quaternion.LookRotation(_velocity.normalized, Vector3.up);
        }

        // 伸ばしたぶんは横で絞る。ここも体積の話で、絞らないと落ちるほど太る。
        float squash = 1f / Mathf.Sqrt(stretch);

        var scale = new Vector3(
            diameter * wobble.x * squash,
            diameter * wobble.y * squash,
            diameter * wobble.z * stretch);

        if (_core != null)
            _core.localScale = scale * 0.62f;
        if (_skin != null)
        {
            _skin.localScale = scale;

            // 止まっている間は下へ垂れる。真球のまま浮いていると、重さのない光球になる。
            _skin.localPosition = IsIdle
                ? Vector3.down * (diameter * 0.055f)
                : Vector3.zero;
        }

        TickLumps(scale);
        TickStrands();
        TryDrip(speed);
    }

    /// <summary>
    /// 痙攣。1本の軸を短く強く潰して跳ね返す。
    ///
    /// <b>ここが「気持ち悪い」の担当。</b>
    /// 一定の脈動は、どれだけ細かくても生き物として美しくなってしまう。
    /// 予告なく一拍だけ形が壊れると、制御されていない物＝不快な物として読まれる。
    /// </summary>
    Vector3 EvaluateSpasm()
    {
        if (spasmAmount < 0.001f)
            return Vector3.zero;

        if (Time.time >= _nextSpasmAt)
        {
            // 溜め中は間隔を空けて強く出す（＝えずき）。飛翔中は細かく弱く（＝震え）。
            bool idle = IsIdle;
            float lo = Mathf.Max(0.05f, spasmIntervalRange.x * (idle ? 1.3f : 0.6f));
            float hi = Mathf.Max(lo + 0.05f, spasmIntervalRange.y * (idle ? 1.3f : 0.6f));

            _nextSpasmAt = Time.time + Random.Range(lo, hi);
            _spasmStartedAt = Time.time;
            _spasmAxis = Random.Range(0, 3);
            _spasmStrength = spasmAmount * (idle ? Random.Range(0.75f, 1.15f) : Random.Range(0.3f, 0.6f));
        }

        // 減衰する振動。1周期ぶんだけ鳴らして消す ―― 何度も揺れると弾力のあるゴムになる。
        float life = 0.26f;
        float u = (Time.time - _spasmStartedAt) / life;
        if (u < 0f || u > 1f)
            return Vector3.zero;

        float envelope = Mathf.Exp(-4.5f * u);
        float kick = -Mathf.Sin(u * Mathf.PI * 2f) * envelope * _spasmStrength;

        // 潰した軸のぶんを、残りの2軸へ半分ずつ逃がす。逃がさないと体積が動いて
        // 「大きさが変わった」に読まれ、痙攣にならない。
        var result = new Vector3(-kick * 0.5f, -kick * 0.5f, -kick * 0.5f);
        result[_spasmAxis] = kick;
        return result;
    }

    /// <summary>
    /// 粒を動かす。膜と同じ変形に乗せるが、粒自身は丸いまま保つ ――
    /// 親のスケールを継がせると粒まで歪んで、何が起きているか読めなくなる。
    /// </summary>
    void TickLumps(Vector3 scale)
    {
        if (_lumps.Count == 0)
            return;

        float drift = lumpDriftDegreesPerSecond * Time.deltaTime;

        for (int i = 0; i < _lumps.Count; i++)
        {
            Lump lump = _lumps[i];
            if (lump.Body == null)
                continue;

            // 向きをゆっくり回す。止まっていると「埋め込まれた飾り」に見える。
            lump.Direction = Quaternion.AngleAxis(drift, lump.DriftAxis) * lump.Direction;

            // 中心からの距離もゆっくり呼吸させる。時々表面から突き出て、また沈む。
            float breath = 0.86f + 0.22f * Mathf.Sin(Time.time * 0.9f + lump.BreathPhase);
            float radius = lump.Radius * breath;

            // 膜と同じ楕円に沿わせる。膜が伸びたとき粒だけ球のまま並ぶと、剥がれて見える。
            lump.Body.localPosition = Vector3.Scale(lump.Direction * radius, scale * 0.5f);
            lump.Body.localScale = Vector3.one * (diameter * lump.Size);

            _lumps[i] = lump;
        }
    }

    /// <summary>
    /// 糸を保つ。切れた本数を数えて足りなければ新しく垂らす。
    ///
    /// 溜め中は本数を増やす ―― あの数秒はいちばん画面が退屈で、
    /// かつプレイヤーが<b>一番よく塊を見ている</b>時間なので、密度を上げる価値が高い。
    /// </summary>
    void TickStrands()
    {
        if (strandCount <= 0)
            return;

        for (int i = _strands.Count - 1; i >= 0; i--)
        {
            if (_strands[i] == null)
                _strands.RemoveAt(i);
        }

        int want = IsIdle ? strandCount : Mathf.Max(1, strandCount - 1);
        if (_strands.Count >= want)
            return;

        var strand = SludgeStrand.Create(
            this, skinColor, bileColor, rimColor, rimGain * 0.7f, strandLength, strandGrowSeconds);
        if (strand != null)
            _strands.Add(strand);
    }

    void TryDrip(float speed)
    {
        if (!dripWhileFlying || Time.time < _nextDripAt)
            return;

        // 止まっている間（顔の前で練っている間）は垂らさない。
        // 練り上げ中に雫が落ち続けると、溜めではなく「漏れている」に見える ――
        // そこは糸（SludgeStrand）が受け持つ。
        if (speed < 0.6f)
            return;

        _nextDripAt = Time.time + dripInterval;

        GameObject drop = CreateBall("SludgeDrip", skinColor, rimGain * 0.5f, opaque: false);
        drop.transform.position = transform.position + Random.insideUnitSphere * (diameter * 0.4f);
        drop.transform.localScale = Vector3.one * (diameter * dripScale * Random.Range(0.7f, 1.25f));

        // 弾の子にしない。弾が消えると雫まで一緒に消えて、軌跡が残らない。
        //
        // 飛翔中の雫は染みを残さない。残すと、通り道の床が端から端まで
        // 汚れの帯になって「どこに落ちたか」が読めなくなる ――
        // 汚れは着弾点の情報でもあるので、撒きすぎると意味が消える。
        var fall = drop.AddComponent<SludgeDroplet>();
        fall.Begin(_velocity * 0.15f + Random.insideUnitSphere * 0.4f, dripLifeSeconds, null);
    }

    public override void PlayImpact(Vector3 point, Vector3 incomingDirection)
    {
        // 床の向きは<b>1回だけ</b>解いて全層で使い回す。
        // 層ごとに Raycast すると、段差や斜面で輪と染みと煙がそれぞれ別の面に乗り、
        // 着弾点がばらける ―― どれか1枚でも浮くと、まとめて作り物に見える。
        Vector3 floorPoint = point;
        Vector3 floorNormal = Vector3.up;
        if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out RaycastHit floorHit, 5f,
                ~0, QueryTriggerInteraction.Ignore))
        {
            floorPoint = floorHit.point;
            floorNormal = floorHit.normal;
        }

        float pool = Mathf.Max(0.05f, splatDiameter * impactScale);

        // 弾ける瞬間の膨らみ。<b>一番速い層</b>で、3〜4フレームで消える。
        //
        // 飛沫と染みだけだと「落ちて汚れた」までしか言えず、
        // 潰れた瞬間そのものが画面に出ない。目が最初に捉えるのはこれ。
        if (burstFlash)
            SpawnBurst(point);

        // 飛沫。飛んできた向きの<b>逆側へ広がる</b>ように偏らせる ――
        // 全方位へ均等に散らすと爆発に見えて、叩きつけられた感じが出ない。
        Vector3 back = -incomingDirection;
        for (int i = 0; i < splashCount; i++)
        {
            GameObject drop = CreateBall("SludgeSplash", skinColor, rimGain * 0.6f, opaque: false);
            drop.transform.position = point;
            drop.transform.localScale =
                Vector3.one * (diameter * impactScale * Random.Range(0.12f, 0.32f));

            Vector3 dir = (back + Random.insideUnitSphere * 1.1f).normalized;
            dir.y = Mathf.Abs(dir.y) * 0.9f + 0.25f;   // 必ず少し上へ跳ねさせる

            var fall = drop.AddComponent<SludgeDroplet>();

            // 飛沫は落ちた先にも小さな染みを残す。
            // 本体の染み1枚だけだと輪郭が円のままで「置かれた絵」に見えるが、
            // 周りに小さいのが散ると、飛び散って付いた汚れになる。
            fall.Begin(
                dir * splashSpeed * impactScale * Random.Range(0.55f, 1.3f),
                Random.Range(0.5f, 1.1f),
                leavesStain ? this : null);
        }

        // 溜まりは<b>2枚</b>置く。1枚だと、どれだけ大きくしても「濃さが一定の円」で、
        // 中心と縁の区別が付かない ―― 厚みは濃淡の差でしか出ない。
        if (splatDiameter > 0.01f)
        {
            SpawnSplat(floorPoint, pool * Random.Range(0.9f, 1.15f), splatLifeSeconds);
            SpawnSplat(floorPoint, pool * Random.Range(0.45f, 0.6f), splatLifeSeconds * 0.85f);
        }

        // 余韻。輪 → 灯り → 縁の黒煙 → 立ち上る霧 → 泡。全部 1 秒少しで引く。
        SludgeImpactPlume.Play(
            floorPoint, floorNormal, pool,
            skinColor, bileColor, rimColor,
            mistCount, edgeSmokeCount, bubbleCount, impactCastsLight);
    }

    void SpawnBurst(Vector3 point)
    {
        // <b>ここだけは光らせる。</b>
        // 塊本体は「光を返す物」として作ってあるが、弾けた瞬間だけは
        // 目を引き付ける必要があるので、面の中まで光る古い作り（発光マテリアル）を使う。
        var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flash.name = "SludgeBurst";
        DisableColliders(flash);
        flash.transform.position = point;
        flash.transform.localScale = Vector3.one * diameter * 0.6f;

        var renderer = flash.GetComponent<Renderer>();
        renderer.sharedMaterial = BuildGlowMaterial(rimColor, rimGain * 2.6f);
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        var pop = flash.AddComponent<SludgeBurstPop>();
        pop.Begin(
            renderer.sharedMaterial,
            diameter * 0.6f,
            diameter * burstScale * impactScale,
            burstSeconds);
    }

    /// <summary>
    /// 床に染みを1枚置く。飛沫が着地したときもここを通る。
    /// </summary>
    public void SpawnSplat(Vector3 point, float size, float lifeSeconds)
    {
        // 床を探して、その面に伏せる。見つからなければ水平に置く。
        Vector3 position = point + Vector3.up * 0.02f;
        Vector3 normal = Vector3.up;

        if (Physics.Raycast(point + Vector3.up * 0.4f, Vector3.down, out RaycastHit hit, 4f,
                ~0, QueryTriggerInteraction.Ignore))
        {
            position = hit.point + hit.normal * 0.02f;
            normal = hit.normal;
        }

        // <b>Quad の面は +Z を向いている。</b>
        // 床に伏せるには「+Z を床の法線に合わせる」が正解で、
        // ここを Euler(90,…) で書くと面が<b>床の内側</b>を向き、
        // 上から見たとき何も描かれない ―― 染みを置いたつもりで見えない、になる。
        Quaternion rotation =
            Quaternion.AngleAxis(Random.value * 360f, normal)
            * Quaternion.FromToRotation(Vector3.forward, normal);

        GameObject splat = GameObject.CreatePrimitive(PrimitiveType.Quad);
        DisableColliders(splat);
        splat.name = "SludgeSplat";
        splat.transform.SetPositionAndRotation(position, rotation);
        splat.transform.localScale = Vector3.one * Mathf.Max(0.05f, size);

        var renderer = splat.GetComponent<Renderer>();

        // 染みは頂点を動かさない（crawl = 0）。板を波打たせると床から浮いて剥がれる。
        // 斑だけは効かせる ―― 均一に塗られた円は「置いたステッカー」に見える。
        Material mat = BuildGooMaterial(skinColor, bileColor, rimColor, rimGain * 0.15f,
            opaque: false, crawl: 0f);

        // 縁を落とした丸いテクスチャを1枚作って掛ける。真円のべた塗りは記号に見える。
        Texture2D blob = GetSplatTexture();
        if (blob != null)
        {
            if (mat.HasProperty("_BaseMap"))
                mat.SetTexture("_BaseMap", blob);
            if (mat.HasProperty("_MainTex"))
                mat.SetTexture("_MainTex", blob);
        }

        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        var fade = splat.AddComponent<SludgeSplatFade>();
        fade.Begin(mat, lifeSeconds);
    }

    static Texture2D s_splatTexture;

    /// <summary>
    /// 染み用の丸いテクスチャ。中心が濃く縁がぼける + 輪郭を崩す。
    /// 1枚作って全員で使い回す（着弾のたびに作ると戦闘中に確実に漏れる）。
    /// </summary>
    static Texture2D GetSplatTexture()
    {
        if (s_splatTexture != null)
            return s_splatTexture;

        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            name = "T_SludgeSplat",
        };

        // 角度ごとに半径を揺らして、真円をやめる。
        // 完全な円は自然界に無いので、円であること自体が記号になってしまう。
        float seed = 7.13f;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float angle = Mathf.Atan2(dy, dx);

                float lobes =
                    0.13f * Mathf.Sin(angle * 3f + seed)
                    + 0.07f * Mathf.Sin(angle * 5f - seed * 2f)
                    + 0.04f * Mathf.Sin(angle * 9f + seed * 3f);

                float edge = 0.78f + lobes;
                float a = Mathf.Clamp01(1f - Mathf.InverseLerp(edge * 0.55f, edge, r));
                a = Mathf.SmoothStep(0f, 1f, a);

                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        s_splatTexture = tex;
        return tex;
    }

    // ── 組み立て ─────────────────────────────────────

    GameObject CreateBall(string label, Color color, float gain, bool opaque)
    {
        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = label;
        DisableColliders(ball);

        var renderer = ball.GetComponent<Renderer>();
        renderer.sharedMaterial = BuildGooMaterial(color, bileColor, rimColor, gain, opaque, crawl: -1f);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return ball;
    }

    internal static void DisableColliders(GameObject target)
    {
        foreach (Collider col in target.GetComponentsInChildren<Collider>(true))
            Destroy(col);
    }

    static Shader s_gooShader;
    static bool s_gooShaderSearched;

    /// <summary>
    /// 専用シェーダを1度だけ探す。
    /// 見つからなければ URP/Lit へ落として、<b>見た目は劣るが必ず動く</b>状態を保つ。
    /// （ビルドで剥がれないよう Graphics Settings の Always Included Shaders に入れてある）
    /// </summary>
    static Shader GooShader
    {
        get
        {
            if (!s_gooShaderSearched)
            {
                s_gooShaderSearched = true;
                s_gooShader = Shader.Find("RogueAI/VFX/SludgeGoo");
            }
            return s_gooShader;
        }
    }

    /// <param name="crawl">
    /// 表面を這わせる量。負を渡すと既定値（球用）。0 で無効（板＝染み用）。
    /// </param>
    internal static Material BuildGooMaterial(
        Color color, Color bile, Color rim, float gain, bool opaque, float crawl)
    {
        Shader shader = GooShader;
        if (shader == null)
            return BuildFallbackMaterial(color, gain, opaque);

        var mat = new Material(shader);
        ApplyGooColor(mat, color, bile, rim, gain);

        if (mat.HasProperty("_CrawlAmount"))
            mat.SetFloat("_CrawlAmount", crawl < 0f ? 0.11f : crawl);

        // 不透明と半透明をここで分ける。
        // <b>芯まで半透明にしてはいけない</b> ―― 同心の球が2枚とも半透明だと
        // 描画順が中心距離で決まらず、毎フレーム前後が入れ替わってちらつく。
        if (opaque)
        {
            mat.SetFloat("_SrcBlend", (float)BlendMode.One);
            mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            mat.SetFloat("_ZWrite", 1f);
            mat.renderQueue = (int)RenderQueue.Geometry;
        }
        else
        {
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.renderQueue = (int)RenderQueue.Transparent;
        }

        return mat;
    }

    static void ApplyGooColor(Material mat, Color color, Color bile, Color rim, float gain)
    {
        if (mat == null)
            return;

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);

        // 専用シェーダが無い（フォールバック）ときは、以降のプロパティが全部無い。
        if (!mat.HasProperty("_BileColor"))
        {
            if (mat.HasProperty("_EmissionColor"))
                mat.SetColor("_EmissionColor", color * Mathf.Max(0f, gain));
            return;
        }

        mat.SetColor("_BileColor", bile);
        mat.SetColor("_RimColor", rim);

        // 深部の色は本体から作る。別に持たせると調整点が増えるだけで、
        // 「本体より暗くて彩度が低い」以上のことはしていない。
        mat.SetColor("_DeepColor", new Color(color.r * 0.18f, color.g * 0.2f, color.b * 0.14f, 1f));
        mat.SetFloat("_RimStrength", Mathf.Max(0f, gain));
    }

    /// <summary>専用シェーダが見つからないときの逃げ道。従来の URP/Lit。</summary>
    static Material BuildFallbackMaterial(Color color, float gain, bool opaque)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Standard");

        var mat = new Material(shader);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);
        if (mat.HasProperty("_Smoothness"))
            mat.SetFloat("_Smoothness", 0.9f);
        if (mat.HasProperty("_Metallic"))
            mat.SetFloat("_Metallic", 0f);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.SetColor("_EmissionColor", color * Mathf.Max(0f, gain));
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        if (!opaque)
            MakeTransparent(mat);

        return mat;
    }

    /// <summary>弾ける瞬間だけに使う発光マテリアル。面の中まで光る。</summary>
    static Material BuildGlowMaterial(Color color, float gain)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Standard");

        var mat = new Material(shader);

        // Unlit には _EmissionColor が無いので、<b>ベース色そのものを 1 より上へ振る</b>。
        // ここを emission だけで書くと Unlit に落ちたとき一度も滲まず、
        // 「光っているつもりで光っていない」閃光になる。
        float g = Mathf.Max(0f, gain);
        var hot = new Color(color.r * g, color.g * g, color.b * g, color.a);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hot);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", hot);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.SetColor("_EmissionColor", hot);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        MakeTransparent(mat);
        return mat;
    }

    /// <summary>
    /// URP のマテリアルを実行時に半透明へ倒す。
    /// インスペクタで Surface Type を切り替えたときにエディタが書く値と同じものを、
    /// 手で全部書いている（1つでも抜けると不透明のままか、描画順が壊れる）。
    /// </summary>
    static void MakeTransparent(Material mat)
    {
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetFloat("_AlphaClip", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.renderQueue = (int)RenderQueue.Transparent;
    }
}

/// <summary>
/// 塊からぶら下がる糸。伸びて、細くなって、切れる。
///
/// <b>雫との違いが「粘度」そのもの。</b>
/// 落ちる雫は「液体である」までしか言わない ―― 水でも同じ絵になる。
/// ぶら下がったまま伸び続け、限界で切れて縮む物は、粘る液体でしか有り得ない。
/// 溜め中（顔の前で練っている数秒）は、ここが画面の主役になる。
///
/// 親のスケールも回転も継がないよう、位置と向きは毎フレーム自分で world へ書く。
/// 塊は進行方向を向いて回るので、子として素直に付けると糸が横を向いて
/// 「生えた角」になる ―― 糸は<b>必ず真下へ</b>垂れていないと糸に見えない。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeStrand : MonoBehaviour
{
    SludgeGlobVfx _source;
    Transform _neck;      // 細長い本体
    Transform _bead;      // 先端の玉。これが「今にも落ちそう」を担当する
    Material _material;
    Vector3 _anchorDirection;
    float _bornAt;
    float _growSeconds;
    float _maxLength;
    bool _snapped;
    float _snappedAt;

    public static SludgeStrand Create(
        SludgeGlobVfx source, Color skin, Color bile, Color rim, float gain,
        float lengthRatio, float growSeconds)
    {
        if (source == null)
            return null;

        var go = new GameObject("SludgeStrand");
        var strand = go.AddComponent<SludgeStrand>();
        strand.Build(source, skin, bile, rim, gain, lengthRatio, growSeconds);
        return strand;
    }

    void Build(SludgeGlobVfx source, Color skin, Color bile, Color rim, float gain,
        float lengthRatio, float growSeconds)
    {
        _source = source;
        _bornAt = Time.time;

        // 長さも速さも1本ずつばらす。揃うと「同時に生えた飾り」になる ――
        // 同じ物が同じ拍で動くと、有機物ではなく仕掛けとして読まれる。
        _growSeconds = Mathf.Max(0.05f, growSeconds * Random.Range(0.7f, 1.35f));
        _maxLength = Mathf.Max(0.05f, lengthRatio * Random.Range(0.6f, 1.15f));

        // 付け根は下半球から。上から糸が出ると、垂れているのではなく刺さって見える。
        Vector3 dir = Random.onUnitSphere;
        dir.y = -Mathf.Abs(dir.y) * 0.75f - 0.35f;
        _anchorDirection = dir.normalized;

        _material = SludgeGlobVfx.BuildGooMaterial(
            skin, bile, rim, gain, opaque: false, crawl: 0.04f);

        _neck = BuildPart(PrimitiveType.Capsule, "Neck");
        _bead = BuildPart(PrimitiveType.Sphere, "Bead");
    }

    Transform BuildPart(PrimitiveType type, string label)
    {
        var part = GameObject.CreatePrimitive(type);
        part.name = label;
        SludgeGlobVfx.DisableColliders(part);
        part.transform.SetParent(transform, false);

        var renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = _material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return part.transform;
    }

    void LateUpdate()
    {
        if (_source == null)
        {
            Destroy(gameObject);
            return;
        }

        float d = _source.Diameter;
        Vector3 anchor = _source.transform.position + _anchorDirection * (d * 0.42f);

        if (!_snapped)
        {
            float u = Mathf.Clamp01((Time.time - _bornAt) / _growSeconds);

            // 出だしは速く、伸びきる手前で粘る。等速で伸びるとゴム紐に見える。
            float eased = 1f - Mathf.Pow(1f - u, 2.2f);
            float length = d * _maxLength * eased;

            // 伸びるほど細く。太さが変わらないと、糸ではなく棒になる。
            float thickness = d * Mathf.Lerp(0.20f, 0.045f, eased);

            Place(anchor, length, thickness);

            if (u >= 1f)
                Snap(anchor, length, d);
            return;
        }

        // 切れたあと：残った付け根が素早く縮んで消える。
        float s = (Time.time - _snappedAt) / 0.18f;
        if (s >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        Place(anchor, d * _maxLength * 0.35f * (1f - s), d * 0.08f * (1f - s));
    }

    /// <summary>付け根から真下へ伸ばして置く。</summary>
    void Place(Vector3 anchor, float length, float thickness)
    {
        length = Mathf.Max(0.001f, length);
        thickness = Mathf.Max(0.001f, thickness);

        transform.position = anchor;
        transform.rotation = Quaternion.identity;

        // Capsule は高さ2・半径0.5。Y を length/2 にすると全長が length になる。
        _neck.localPosition = new Vector3(0f, -length * 0.5f, 0f);
        _neck.localScale = new Vector3(thickness, Mathf.Max(thickness, length * 0.5f), thickness);

        // 先端の玉は糸より太い。ここに重さが溜まっていると、切れる予感が出る。
        _bead.localPosition = new Vector3(0f, -length, 0f);
        _bead.localScale = Vector3.one * (thickness * 2.4f);
    }

    /// <summary>切れる。落ちるぶんは雫として世界へ切り離す。</summary>
    void Snap(Vector3 anchor, float length, float d)
    {
        _snapped = true;
        _snappedAt = Time.time;

        var drop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        drop.name = "SludgeStrandDrop";
        SludgeGlobVfx.DisableColliders(drop);
        drop.transform.position = anchor + Vector3.down * length;
        drop.transform.localScale = Vector3.one * (d * 0.16f);

        var renderer = drop.GetComponent<Renderer>();

        // 雫は自分でマテリアルを片付けるので、糸のものを共有させない。
        renderer.sharedMaterial = new Material(_material);
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        // 溜め中に足元へ点々と染みが溜まっていくのは狙いどおり ――
        // 「ここで練っていた」が床に残る。
        var fall = drop.AddComponent<SludgeDroplet>();
        fall.Begin(Vector3.down * 0.6f, 1.4f, _source);
    }

    void OnDestroy()
    {
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>
/// 落ちて消える雫。弾から切り離して置くので、弾が消えても軌跡として残る。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeDroplet : MonoBehaviour
{
    Vector3 _velocity;
    float _dieAt;
    float _life;
    Vector3 _baseScale;
    Material _material;
    bool _landed;
    SludgeGlobVfx _stainSource;

    /// <param name="stainSource">
    /// 着地した場所に小さな染みを残させたいときだけ渡す。null なら残さない。
    /// 飛翔中に垂れる雫はここを null にしてある（通り道が汚れの帯になるため）。
    /// </param>
    public void Begin(Vector3 velocity, float lifeSeconds, SludgeGlobVfx stainSource)
    {
        _velocity = velocity;
        _life = Mathf.Max(0.05f, lifeSeconds);
        _dieAt = Time.time + _life;
        _baseScale = transform.localScale;
        _stainSource = stainSource;

        var renderer = GetComponentInChildren<Renderer>();
        if (renderer != null)
            _material = renderer.sharedMaterial;
    }

    void Update()
    {
        float remaining = _dieAt - Time.time;
        if (remaining <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        if (!_landed)
        {
            _velocity += 22f * Time.deltaTime * Vector3.down;
            Vector3 step = _velocity * Time.deltaTime;

            // 床に着いたら止めて潰す。すり抜けて床下へ消えると、
            // 落ちた実感が「消えた」に変わる。
            if (Physics.Raycast(transform.position, step.normalized, out RaycastHit hit,
                    step.magnitude + 0.02f, ~0, QueryTriggerInteraction.Ignore))
            {
                transform.position = hit.point + hit.normal * 0.01f;
                _landed = true;
                _velocity = Vector3.zero;
                _baseScale = new Vector3(_baseScale.x * 1.4f, _baseScale.y * 0.25f, _baseScale.z * 1.4f);
                transform.rotation = Quaternion.identity;

                // 着いた場所に小さな染みを置く。粒そのものは1秒足らずで消えるが、
                // 汚れは残る ―― 「飛び散った跡」はこちらが担当する。
                if (_stainSource != null)
                {
                    float size = Mathf.Max(0.08f, _baseScale.x * 2.2f);
                    _stainSource.SpawnSplat(hit.point, size, Random.Range(5f, 9f));
                    _stainSource = null;
                }
            }
            else
            {
                transform.position += step;

                // 飛んでいる間は進行方向へ引き伸ばす。
                // 等方の球がいくつも飛ぶと「散らばった粒」だが、伸びると「飛沫」になる ――
                // 速さは形でしか伝わらない。
                float speed = _velocity.magnitude;
                if (speed > 1.2f)
                    transform.rotation = Quaternion.LookRotation(_velocity / speed, Vector3.up);
            }
        }

        // 終わり際だけ縮めて消す。最初から縮め始めると、雫が最初から死にかけて見える。
        float u = Mathf.Clamp01(remaining / _life);
        float shrink = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u * 3f));

        Vector3 scale = _baseScale * shrink;
        if (!_landed)
        {
            float stretch = 1f + Mathf.Clamp01(_velocity.magnitude / 9f) * 1.1f;
            scale = new Vector3(
                scale.x / Mathf.Sqrt(stretch),
                scale.y / Mathf.Sqrt(stretch),
                scale.z * stretch);
        }
        transform.localScale = scale;

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");
            c.a *= shrink > 0.001f ? 1f : 0f;
            _material.SetColor("_BaseColor", c);
        }
    }

    void OnDestroy()
    {
        // 実行時に作ったマテリアルは自分で片付ける。放っておくと戦闘のたびに漏れる。
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>
/// 床に残る染み。<b>広がる → 留まる → 最後に薄れる</b>の3拍で消える。
///
/// 寿命いっぱいかけて連続に薄めると、置いた瞬間から消えかけているので
/// 「汚れ」ではなく「光った跡」に見える。ほとんどの時間は濃いまま置いておいて、
/// 終わりの3割で一気に引くほうが、汚れとして読まれる。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeSplatFade : MonoBehaviour
{
    /// <summary>
    /// 生きている染みの上限。
    ///
    /// 長く残すほど画面に溜まるので、上限が要る。
    /// 超えたら<b>一番古いものから</b>早送りで消す ――
    /// 新しいほうを間引くと、いま起きたことが画面に出なくなる。
    /// </summary>
    const int MaxLiveSplats = 28;

    static readonly List<SludgeSplatFade> s_live = new();

    Material _material;
    float _startAlpha;
    float _spawnedAt;
    float _dieAt;
    float _life;
    Vector3 _baseScale;

    public void Begin(Material material, float lifeSeconds)
    {
        _material = material;
        _life = Mathf.Max(0.1f, lifeSeconds);
        _spawnedAt = Time.time;
        _dieAt = _spawnedAt + _life;
        _baseScale = transform.localScale;

        if (_material != null && _material.HasProperty("_BaseColor"))
            _startAlpha = _material.GetColor("_BaseColor").a;

        s_live.Add(this);
        TrimOldest();
    }

    static void TrimOldest()
    {
        for (int i = s_live.Count - 1; i >= 0; i--)
        {
            if (s_live[i] == null)
                s_live.RemoveAt(i);
        }

        while (s_live.Count > MaxLiveSplats)
        {
            SludgeSplatFade oldest = s_live[0];
            s_live.RemoveAt(0);
            if (oldest != null)
                oldest.HurryOut();
        }
    }

    /// <summary>上限を超えたときに、残り 0.6 秒へ切り詰める。</summary>
    void HurryOut()
    {
        _dieAt = Mathf.Min(_dieAt, Time.time + 0.6f);
        _life = Mathf.Max(0.1f, _dieAt - _spawnedAt);
    }

    void Update()
    {
        float remaining = _dieAt - Time.time;
        if (remaining <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        float age = Time.time - _spawnedAt;

        // 1. 広がる（最初の 0.12 秒）。叩きつけられて潰れ広がる動き。
        //    最初から最大だと「貼られた」に見える。
        float grow = Mathf.SmoothStep(0.45f, 1f, Mathf.Clamp01(age / 0.12f));

        // そのあとごくゆっくり滲み続ける。止まりきると絵になるが、
        // 動き続けると濡れている物として読まれる。
        grow *= 1f + Mathf.Clamp01(age / _life) * 0.08f;
        transform.localScale = _baseScale * grow;

        // 2. 留まる → 3. 最後の3割で薄れる。
        float u = Mathf.Clamp01(remaining / _life);
        float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.3f));

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");
            c.a = _startAlpha * alpha;
            _material.SetColor("_BaseColor", c);
        }
    }

    void OnDestroy()
    {
        s_live.Remove(this);

        // 実行時に作ったマテリアルは自分で片付ける。放っておくと戦闘のたびに漏れる。
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>
/// 潰れた瞬間に一度だけ膨らんで消える層。
/// 速さで存在を示すので、尺は数フレームに収める。
/// </summary>
[DisallowMultipleComponent]
public sealed class SludgeBurstPop : MonoBehaviour
{
    Material _material;
    float _startAlpha;
    float _from;
    float _to;
    float _startedAt;
    float _life;

    public void Begin(Material material, float fromDiameter, float toDiameter, float seconds)
    {
        _material = material;
        _from = fromDiameter;
        _to = toDiameter;
        _life = Mathf.Max(0.02f, seconds);
        _startedAt = Time.time;

        if (_material != null && _material.HasProperty("_BaseColor"))
            _startAlpha = _material.GetColor("_BaseColor").a;
    }

    void Update()
    {
        float u = (Time.time - _startedAt) / _life;
        if (u >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        // 出だしが一番速い曲線。等速で膨らむと「風船」に見えて、弾けたことにならない。
        float eased = 1f - (1f - u) * (1f - u);
        transform.localScale = Vector3.one * Mathf.Lerp(_from, _to, eased);

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");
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
