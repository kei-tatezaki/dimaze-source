using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// ファイアボルトの詠唱演出 ―― <b>「熾火が吸い寄せられ、そこで火球に点火する」</b>。
///
/// プレイヤーの杖もウィザードも、溜めはこれ1枚で担当する。
/// <b>撃ち手が違っても同じ技は同じ顔をしていなければならない</b> ――
/// 見た目が別物だと、敵の詠唱を見て覚えたことがプレイヤー側で使い回せない。
///
/// <b>「膨らむ球」をやめる理由。</b>
/// 今までの溜めは、杖側が逃げ道で作る単色の Unlit 球と、ウィザード側の
/// Sphere メッシュ（WizardFireBoltVisual）―― どちらも<b>大きくなる玉</b>だった。
/// 大きくなるだけの玉は「そこに何かが在る」しか言えず、
/// <b>どこから来た火なのか</b>を一度も語らない。だから溜めの数秒に理由が無い。
/// 解像度やシェーダを上げても、この空白は埋まらない。
///
/// 骨格は <see cref="IceSpearFormationVfx"/> と同じ ―― 周囲から材料が集まり、
/// <b>吸われた数だけ</b>中央の物が育つ。溜めの長さが「材料を集める時間」として読める。
///
/// <b>ただし火は槍と違って、形が完成を語らない。</b>
/// 氷槍は「伸びきったら完成」で済むが、炎は最初から最後まで丸い。
/// そこで火は<b>安定</b>で完成を語らせる ――
///
///   序盤: 芯は暗く斑で、軸ごとに激しく暴れる（＝まだ火になっていない燃え屑）
///   終盤: 揺れが収まり、白熱した核が座って、輪郭が締まる（＝弾として撃てる火）
///
/// 揺れが止まることが「固まった」の代わりになる。
/// </summary>
[DisallowMultipleComponent]
public sealed class FireBoltChargeVfx : MonoBehaviour, IChargeProgressVfx, IChargeStageVfx
{
    [Header("火球（中央で形成される本体）")]
    [Tooltip("<b>飛んでいく弾そのもの</b>（FX_FireBoltBody）を入れる。\n\n"
        + "溜めの中央に育てる火球と、発射後に飛ぶ弾を<b>同じプレハブ</b>にするのが要点。\n"
        + "別々に作ると、どれだけ色を合わせても発射の瞬間に別物へ入れ替わったように見える ――"
        + "『溜めた物が飛んでいった』は、同一の物であることでしか言えない。\n\n"
        + "空なら下の直径指定で光る球を組む（素材が無くても設計の検証を止めないための逃げ道）。")]
    [SerializeField] GameObject formedBodyPrefab;

    [Tooltip("育ちきったときの火球の倍率。\n\n"
        + "<b>撃つ側の visualScale と同じ値にすること。</b>\n"
        + "（PlayerStaffProjectileSpell.visualScale / SpawnFireBoltSkillEffect.visualScale）\n\n"
        + "育ちきり＝発射後に飛ぶ弾と同じ大きさ、が溜めと飛翔を繋ぐ唯一の約束なので、"
        + "弾の側だけ大きくすると発射の瞬間に一段膨らんで別物に見える。逆なら縮んで見える。")]
    [SerializeField, Min(0.05f)] float formedBodyScale = 1f;

    [Tooltip("逃げ道の球を使うときの、完成時の白熱した核の直径（m）。")]
    [SerializeField, Min(0.02f)] float coreDiameter = 0.30f;

    [Tooltip("逃げ道の球を使うときの、完成時の外炎の直径（m）。\n"
        + "核より明確に大きくすること ―― 同じ大きさだと層が見えず、明るいだけの1枚の玉になる。\n"
        + "発射の閃光の大きさもここを基準にする。")]
    [SerializeField, Min(0.02f)] float shellDiameter = 0.52f;

    [Tooltip("形成開始時の大きさ比。0 にすると<b>どこに集まっているのか</b>が見えなくなり、"
        + "熾火が宙で消えているだけになる。")]
    [SerializeField, Range(0.02f, 0.6f)] float startSizeRatio = 0.16f;

    [Header("熾火（吸収シャード）")]
    [Tooltip("集まってくる熾火の数。")]
    [SerializeField, Range(3, 48)] int emberCount = 26;

    [Tooltip("熾火が湧く球殻の半径（m）。\n\n"
        + "<b>撃ち手の体より外に置くこと。</b>内側だと「手の中で光っている」になり、"
        + "空間から掻き集めている絵にならない。")]
    [SerializeField, Min(0.1f)] float spawnRadius = 1.05f;

    [Tooltip("熾火1つの大きさ（m）。\n\n"
        + "<b>小さくすること。</b>大きいと球にしか見えず「黄色い玉が浮いている」になる ――"
        + "燃え屑として読ませるのは大きさではなく、数と、動きに伴う伸び。")]
    [SerializeField, Min(0.005f)] float emberSize = 0.05f;

    [Tooltip("1つの熾火が湧いてから吸われ切るまでに使う進行度の幅。\n"
        + "大きくすると同時に飛んでいる数が増え、小さくすると1個ずつ順に吸われる。")]
    [SerializeField, Range(0.05f, 0.8f)] float emberTravelWindow = 0.30f;

    [Tooltip("最後の熾火が吸われ終わる進行度。1 未満にして、\n"
        + "<b>発射前に火球が座っている一拍</b>を作る ―― ここが「撃てる」の合図になる。")]
    [SerializeField, Range(0.5f, 1f)] float emberLastArrival = 0.88f;

    [Tooltip("熾火が中心へ寄りながら進行方向へ伸びる量。\n\n"
        + "等方の粒がいくつも寄ってくると「散らばった飾り」だが、"
        + "伸びると<b>引きずられている物</b>になる ―― 勢いは形でしか伝わらない。")]
    [SerializeField, Range(0f, 4f)] float emberStretch = 2.6f;

    [Header("引きの筋")]
    [Tooltip("ON: 熾火とは別に、空間が引かれていることを示す細い筋を流す。\n\n"
        + "熾火だけだと「物が飛んできている」までしか言えない。"
        + "螺旋を描いて落ちる筋が重なって初めて、<b>その一点に向きと勢いがある</b>と読める。")]
    [SerializeField] bool spawnSuctionStreaks = true;

    [SerializeField, Min(0f)] float streakRate = 130f;
    [SerializeField, Range(0.1f, 3f)] float streakSize = 0.5f;

    [Tooltip("筋が湧く輪の半径（m）。詠唱の頭。")]
    [SerializeField, Min(0.1f)] float streakRadiusStart = 1.7f;

    [Tooltip("溜まりきったときの輪の半径（m）。ここまで<b>実寸で</b>狭まる。\n"
        + "供給源が締まっていくことが、そのまま「集め終わる」になる。")]
    [SerializeField, Min(0.05f)] float streakRadiusEnd = 0.45f;

    [Tooltip("湧く輪が首を振る速さ（度/秒）。0 で固定。\n\n"
        + "輪は<b>ドーナツ1枚</b>なので、固定すると一平面からしか降ってこない ――"
        + "「円盤から吸っている」に見える。面を回し続けると残像が球殻になり、"
        + "全方位から集まっていると読める。")]
    [SerializeField, Min(0f)] float ringPrecessionDegreesPerSecond = 230f;

    [Header("色")]
    [Tooltip("外炎の色。彩度の高い橙。")]
    [SerializeField] Color flameColor = new(1f, 0.31f, 0.06f, 1f);

    [Tooltip("白熱した核の色。<b>白に寄せること。</b>\n\n"
        + "核まで橙にすると、明るいだけの大きな玉になって層が消える。"
        + "温度差は色相の差でしか出ない ―― 核が白いから外炎が赤く見える。")]
    [SerializeField] Color coreColor = new(1f, 0.87f, 0.60f, 1f);

    [Tooltip("熾火の色。外炎よりやや暗い赤 ―― まだ火になりきっていない燃え屑。")]
    [SerializeField] Color emberColor = new(1f, 0.42f, 0.10f, 1f);

    [Tooltip("発光倍率。ダンジョンのブルームはしきい値 1.35 なので、\n"
        + "1 のままだと「光っているつもりで一度も滲まない」。\n\n"
        + "<b>ただし上げすぎると色が死ぬ。</b>加算合成では R/G/B が全部 1 を超えた時点で\n"
        + "画面上は白 ―― 橙(1, 0.31, 0.06) に 3.6 を掛けると (3.6, 1.12, 0.22) となり、\n"
        + "クリップして<b>黄白</b>になる。炎の色は残らない。\n"
        + "滲みは<b>明るさではなく面積</b>（小さく密に置く）とブルームに任せ、\n"
        + "ここは<b>一番暗いチャンネルが 1 を超えない</b>あたりに留めるのが正解。")]
    [SerializeField, Range(1f, 24f)] float coreGlow = 4.5f;
    [SerializeField, Range(1f, 16f)] float flameGlow = 2f;
    [SerializeField, Range(1f, 12f)] float emberGlow = 1.5f;

    [Header("揺らぎ")]
    [Tooltip("外炎の軸ごとの伸び縮み（形成初期）。\n\n"
        + "<b>火の完成度はここで語る。</b>序盤は大きく暴れ、"
        + "溜まるにつれてこの値が引かれて収まる ―― 揺れが止まることが"
        + "「固まった」の代わりになる。")]
    [SerializeField, Range(0f, 1.2f)] float wobbleAtStart = 0.62f;

    [Tooltip("溜まりきったときの揺れ。0 にすると完全な球で硬く見えるので少し残す。")]
    [SerializeField, Range(0f, 0.6f)] float wobbleAtFull = 0.11f;

    [SerializeField, Range(0.1f, 20f)] float wobbleSpeed = 7.5f;

    [Header("灯り")]
    [Tooltip("ON: 溜め中、周りを照らす。\n\n"
        + "光る物を置くのではなく<b>周りを照らす</b>と、床と壁が色を受けて"
        + "詠唱が画面の中で『場所』を持つ。暗いダンジョンではここが一番効く。")]
    [SerializeField] bool castsLight = true;

    [Tooltip("溜まりきったときの明るさ。<b>飛翔中の弾の灯りと同じ値にすること</b> ――\n"
        + "ここがズレると、発射の瞬間に部屋の明るさが段差になって「別物に入れ替わった」と読まれる。\n"
        + "（FX_FireBoltBody の Glow は intensity 4.5 / range 6）")]
    [SerializeField, Min(0f)] float lightMaxIntensity = 4.5f;
    [SerializeField, Min(0f)] float lightMaxRange = 6f;

    [Header("スタミナ溜め（さらに大きくなる）")]
    [Tooltip("溜めきったときの火球の倍率。\n\n"
        + "<b>杖側の弾の倍率（PlayerStaffProjectileSpell.overchargeScaleMultiplier）と揃えること。</b>"
        + " 育ちきりが原寸1になるのは『溜めた物がそのまま飛ぶ』を守るためなので、"
        + " 1 を超えてよいのは<b>弾も同じだけ大きくなるとき</b>だけ ――"
        + " ここだけ大きくすると、撃った瞬間に縮んで別物に入れ替わったように見える。")]
    [SerializeField, Range(1f, 4f)] float overchargeScaleGain = 1.8f;

    [Tooltip("溜めきったときの核の発光倍率。大きさだけでは"
        + "『限界まで注いだ』が伝わらないので、温度でも語らせる。")]
    [SerializeField, Range(1f, 4f)] float overchargeGlowGain = 1.7f;

    [Header("発射")]
    [Tooltip("ON: 溜まりきった状態で消えたとき、<b>置き土産の閃光</b>を1枚残す。\n\n"
        + "溜め球は発射の瞬間に Destroy されるので、これが無いと"
        + "白熱した玉が<b>ぷつりと消えて</b>別の場所に弾が湧いたように見える。\n"
        + "中断（怯み・見失い）では出ない ―― 撃てなかったことは静かに終わるべき。")]
    [SerializeField] bool flashOnRelease = true;

    [Tooltip("閃光がどこまで膨らむか（外炎の直径に対する比）。")]
    [SerializeField, Range(1f, 8f)] float releaseFlashScale = 3.4f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    /// <summary>
    /// 熾火1つぶんの状態。位置も向きも進行度から毎回解き直すので、速度は持たない。
    /// （進行度は巻き戻ることがある ―― 状態を積むと巻き戻せなくなる）
    /// </summary>
    struct Ember
    {
        public Transform transform;
        public Renderer renderer;
        public Vector3 origin;       // 湧いた位置（ローカル）
        public Vector3 spinAxis;
        public float spinSpeed;
        public float startProgress;  // この進行度から動き出す
        public float size;
    }

    Ember[] _embers;

    /// <summary>形成中の火球。<see cref="formedBodyPrefab"/> があればそれ、無ければ逃げ道の球。</summary>
    Transform _body;

    Transform _shell;
    Transform _core;
    Renderer _shellRenderer;
    Renderer _coreRenderer;
    Material _glowMaterial;
    Light _light;

    /// <summary>灯りを自分で作ったか。ボディが持っていればそれを借りる。</summary>
    bool _ownsLight;

    GameObject _streakHolder;
    SuctionShards _streaks;

    MaterialPropertyBlock _mpb;
    float _progress;
    float _overcharge;
    float _phase;
    float _ringAngle;
    bool _built;

    /// <summary>いまの溜め具合（0〜1）。</summary>
    public float Progress => _progress;

    void Awake()
    {
        // 個体ごとに位相をずらす。揃っていると、複数の詠唱が同じ拍で脈打って
        // 「同じアニメーションを再生している複製」に見える。
        _phase = Random.value * 40f;
        _ringAngle = Random.value * 360f;

        Build();
    }

    public void OnChargeProgress(float progress01)
    {
        if (!_built)
            Build();

        _progress = Mathf.Clamp01(progress01);
        Apply();
    }

    /// <summary>
    /// 溜まりきった<b>その先</b>、スタミナを注いで火球を膨らませている量。
    ///
    /// ここで揺らぎを増やさないのが肝。揺れの収束が「固まった」を語っている以上、
    /// 注いだぶんで暴れ直させると「せっかく固まった火が崩れていく」に見える。
    /// 注いだ量は<b>大きさと温度</b>だけで語らせ、安定はそのまま保つ。
    /// </summary>
    public void OnOvercharge(float overcharge01)
    {
        if (!_built)
            Build();

        // 上限を消した杖では 1 を超える。弾側も同じ値で肥大化するので、
        // ここで丸めると手元の火球だけが小さいままになり、予告と実弾がずれる。
        _overcharge = Mathf.Max(0f, overcharge01);
        Apply();
    }

    /// <summary>
    /// 溜め段階を直接指定された。敵の呪文が「最初から一段階溜まった状態」で撃つための口。
    ///
    /// <b>火は段階もスタミナ溜めも同じ肥大化なので、溜め量として受け直す。</b>
    /// 別経路で太らせると、同じ「一段階」でも手元の球と飛ぶ弾で倍率がずれる。
    ///
    /// 大きいほうを採るのは、杖を持ったプレイヤーが段階付きの呪文を
    /// さらに溜めた場合に、段階の値で上書きして縮めないため。
    /// </summary>
    public void OnChargeStages(float stages)
    {
        OnOvercharge(Mathf.Max(_overcharge, Mathf.Max(0f, stages)));
    }


    void Update()
    {
        // 進行が止まっていても揺らぎと回転だけは進める。完全に静止すると
        // 「固まった置物」に見えて、まだ形成中であることが伝わらない。
        if (_built)
            Apply();
    }

    // ------------------------------------------------------------------
    // 生成
    // ------------------------------------------------------------------

    void Build()
    {
        if (_built)
            return;
        _built = true;

        // 熾火・外炎・核で1枚のマテリアルを共有し、色差は MPB で付ける。
        // 個別に持たせると、詠唱のたびに数十枚のマテリアルが生まれて漏れる。
        _glowMaterial = BuildAdditiveMaterial();

        BuildBody();
        BuildEmbers();

        if (castsLight && _light == null)
            BuildLight();

        if (spawnSuctionStreaks && streakRate > 0.01f)
            BuildStreaks();

        Apply();
    }

    void BuildBody()
    {
        if (formedBodyPrefab != null)
        {
            // <b>飛んでいく弾そのものを、ここで育てる。</b>
            // 溜めの火球と発射後の弾が同一のプレハブなら、発射は
            // 「育ちきった物が前へ出ていった」として繋がる ――
            // 別々に作った2つを色だけ合わせても、この連続感は出ない。
            GameObject go = Instantiate(formedBodyPrefab, transform);
            go.name = "FormingBolt";
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            _body = go.transform;

            // 溜め球は見た目だけ。当たり判定を持ったまま出すと、
            // 詠唱しているだけで敵を削れてしまう。
            foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            // 弾が既に灯りを持っているなら、それを借りて溜め用に振り直す。
            // 自前でもう1つ足すと、詠唱中だけ二重に照らされて色が飛ぶ。
            _light = go.GetComponentInChildren<Light>(true);
            _ownsLight = false;
            return;
        }

        // 逃げ道。外炎を先に作る ―― 撃ち手が万一
        // GetComponentInChildren<Renderer>() で掴みに来ても（IChargeProgressVfx を
        // 持つ間は来ないが）、掴まれるのが外炎なら核の白熱は保たれる。
        _shell = BuildGlowSphere("FireBoltShell", out _shellRenderer);
        _core = BuildGlowSphere("FireBoltCore", out _coreRenderer);
    }

    Transform BuildGlowSphere(string label, out Renderer renderer)
    {
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = label;
        RemoveColliders(sphere);

        sphere.transform.SetParent(transform, false);
        sphere.transform.localScale = Vector3.zero;

        renderer = sphere.GetComponent<Renderer>();
        renderer.sharedMaterial = _glowMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        return sphere.transform;
    }

    void BuildEmbers()
    {
        int count = Mathf.Max(1, emberCount);
        _embers = new Ember[count];

        var root = new GameObject("Embers");
        root.transform.SetParent(transform, false);

        // 乱数は固定シードにしない。同じ技を2回撃ったときに同じ配置だと、
        // 2回目から「アニメーション」に見えてしまう。
        for (int i = 0; i < count; i++)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Ember_" + i;
            RemoveColliders(go);

            go.transform.SetParent(root.transform, false);

            var mr = go.GetComponent<Renderer>();
            mr.sharedMaterial = _glowMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            // 球殻に均す。完全な乱数だと固まって湧く回が出るので、
            // 黄金角で経度を送りながら緯度だけ乱す。
            float golden = i * 2.39996323f;
            float y = Mathf.Lerp(-0.85f, 0.85f, (i + Random.value) / count);
            float ring = Mathf.Sqrt(Mathf.Max(0.02f, 1f - y * y));
            Vector3 dir = new(Mathf.Cos(golden) * ring, y, Mathf.Sin(golden) * ring);

            _embers[i].transform = go.transform;
            _embers[i].renderer = mr;
            _embers[i].origin = dir.normalized * spawnRadius * Random.Range(0.75f, 1.2f);
            _embers[i].spinAxis = Random.onUnitSphere;
            _embers[i].spinSpeed = Random.Range(160f, 520f) * (Random.value < 0.5f ? -1f : 1f);
            _embers[i].size = emberSize * Random.Range(0.6f, 1.4f);

            // 到着時刻をばらす。全部同時に着くと「一斉に消えた」になり、
            // 火球が段階的に育つ因果が見えない。
            _embers[i].startProgress =
                Mathf.Lerp(0f, emberLastArrival - emberTravelWindow, i / (float)count)
                + Random.Range(-0.03f, 0.03f);
        }
    }

    void BuildLight()
    {
        var go = new GameObject("FireBoltChargeLight");
        go.transform.SetParent(transform, false);

        _light = go.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = flameColor;
        _light.shadows = LightShadows.None;
        _light.intensity = 0f;
        _light.range = 1f;
        _ownsLight = true;
    }

    /// <summary>
    /// 引きの筋。<b>自分の子にしない。</b>
    ///
    /// <see cref="SuctionShards"/> は World 空間で走り、発生源が消えると
    /// 落下中の粒も道連れになる ―― 宙を落ちている途中の筋がぷつりと途切れて、
    /// 「飲まれた」ではなく「描画が切れた」に見える。
    /// 世界に別の入れ物を置いて位置だけ渡し、発射で溜め球が消えたあとも
    /// 最後の一粒が落ちきってから畳む。飛び去る弾の後ろで残りが吸い込まれる。
    /// </summary>
    void BuildStreaks()
    {
        _streakHolder = new GameObject("FireBoltGather");

        var settings = SuctionShards.Settings.Default;
        settings.tint = emberColor;
        settings.glowIntensity = emberGlow;
        settings.rate = streakRate;
        settings.sizeMultiplier = streakSize;

        // reach は 1 に固定して、輪の実寸は SetAnchor 側（mouthScale）で決める。
        // 半径を2か所から掛けると、詰めたときにどちらが効いているか分からなくなる。
        settings.reachMultiplier = 1f;

        // 詠唱は1秒前後しかない。落ちるのが遅いと集まりきる前に発射が来て
        // 「途中で切れた」に見える。標準より速く、回転も強めに。
        settings.pullMultiplier = 1.25f;
        settings.spinMultiplier = 1.35f;
        settings.maxParticles = 420;

        _streaks = SuctionShards.Attach(_streakHolder.transform, settings);
    }

    // ------------------------------------------------------------------
    // 毎フレームの絵作り
    // ------------------------------------------------------------------

    void Apply()
    {
        float t = _progress;
        float dt = Time.deltaTime;

        int absorbed = UpdateEmbers(t, dt);

        // 育ちは<b>吸った数</b>で決める。時間で直接育てると、熾火と火球が
        // 同時に進むだけの無関係な2つになり、因果が画面から消える。
        int total = _embers != null ? Mathf.Max(1, _embers.Length) : 1;
        float grown = Mathf.Clamp01(absorbed / (float)total);

        UpdateBody(t, grown);
        UpdateLight(t, grown);
        UpdateStreaks(t);
    }

    /// <returns>吸われ切った熾火の数。</returns>
    int UpdateEmbers(float t, float dt)
    {
        if (_embers == null)
            return 0;

        int absorbed = 0;

        for (int i = 0; i < _embers.Length; i++)
        {
            ref Ember e = ref _embers[i];
            if (e.transform == null)
                continue;

            float local = Mathf.InverseLerp(
                e.startProgress,
                e.startProgress + emberTravelWindow,
                t);

            if (local >= 1f)
            {
                absorbed++;
                if (e.transform.gameObject.activeSelf)
                    e.transform.gameObject.SetActive(false);
                continue;
            }

            if (local <= 0f)
            {
                if (e.transform.gameObject.activeSelf)
                    e.transform.gameObject.SetActive(false);
                continue;
            }

            if (!e.transform.gameObject.activeSelf)
                e.transform.gameObject.SetActive(true);

            // 中心に近いほど速い。等速で寄せると「引かれている」ではなく
            // 「移動している」に見える。
            float pull = local * local;
            Vector3 position = Vector3.Lerp(e.origin, Vector3.zero, pull);
            e.transform.localPosition = position;

            // 湧いた直後に膨らみ、吸われる直前で潰れる。
            float pop = Mathf.Clamp01(local / 0.18f);
            float shrink = 1f - Mathf.Clamp01((local - 0.72f) / 0.28f);
            float size = e.size * pop * shrink;

            // 進行方向へ引き伸ばす。速い（＝中心に近い）ほど長い。
            float stretch = 1f + emberStretch * pull;
            float squash = 1f / Mathf.Sqrt(stretch);

            if (position.sqrMagnitude > 1e-6f && emberStretch > 0.001f)
            {
                // 伸びる軸を中心へ向ける。向きを合わせないと横に伸びて
                // 「潰れた粒」になる。
                e.transform.localRotation = Quaternion.LookRotation(-position.normalized, Vector3.up);
                e.transform.localScale = new Vector3(size * squash, size * squash, size * stretch);
            }
            else
            {
                e.transform.Rotate(e.spinAxis, e.spinSpeed * dt, Space.Self);
                e.transform.localScale = Vector3.one * size;
            }

            // 落ちるほど熱くなる。冷たい燃え屑が、火球に触れる直前に赤熱する。
            ApplyColor(e.renderer, Color.Lerp(emberColor, flameColor, pull), emberGlow * Mathf.Lerp(0.6f, 1.8f, pull));
        }

        return absorbed;
    }

    void UpdateBody(float t, float grown)
    {
        float eased = Mathf.SmoothStep(0f, 1f, grown);

        // 最後のひと押し。全部吸い終わってから発射までの間に一段締まる ――
        // ここが「撃てる」の合図。
        float settle = Mathf.Clamp01(Mathf.InverseLerp(emberLastArrival, 1f, t));
        float snap = 1f + 0.07f * Mathf.Sin(settle * Mathf.PI);

        // <b>揺れが収まることが「固まった」の代わり。</b>
        // 炎は形で完成を語れないので、暴れ方の収束で語らせる。
        float wobbleAmount = Mathf.Lerp(wobbleAtStart, wobbleAtFull, eased);
        float w = Time.time * wobbleSpeed + _phase;

        // 軸ごとに違う周期。同じ周期だと球のまま大きさが変わるだけで、揺らぎに見えない。
        var wobble = new Vector3(
            1f + wobbleAmount * Mathf.Sin(w),
            1f + wobbleAmount * Mathf.Sin(w * 1.27f + 2.3f),
            1f + wobbleAmount * Mathf.Sin(w * 0.81f + 4.9f));

        // 体積をだいたい保つ。保たないと膨らむ瞬間だけ急に大きく見えて、
        // 揺らぎではなく「拡大縮小」として読まれる。
        wobble.x = Mathf.Max(0.2f, wobble.x);
        wobble.y = Mathf.Max(0.2f, wobble.y);
        wobble.z = Mathf.Max(0.2f, wobble.z);
        float volume = wobble.x * wobble.y * wobble.z;
        if (volume > 1e-4f)
            wobble /= Mathf.Pow(volume, 1f / 3f);

        // 育ちきったところで原寸（1）になる。ここが「発射後に飛ぶ弾と同じ大きさ」で、
        // 溜めから飛翔への繋ぎ目を消す唯一の値なので、勝手に 1 を超えさせない。
        //
        // 1 を超えてよい唯一の例外がスタミナ溜め ―― 弾側も同じ倍率で大きくなるので、
        // ここで膨らませたぶんはそのまま飛んでいく。繋ぎ目は保たれる。
        float grow = Mathf.Lerp(startSizeRatio, 1f, eased) * snap
            * Mathf.LerpUnclamped(1f, overchargeScaleGain, _overcharge);

        if (_body != null)
        {
            _body.localScale = wobble * (grow * formedBodyScale);
        }
        else if (_shell != null)
        {
            _shell.localScale = wobble * (shellDiameter * grow);
        }

        if (_core != null)
        {
            // <b>核は外炎より遅れて育つ。</b>先に外側の炎が集まり、
            // 十分溜まってから中心が白熱する ―― 温度が上がる順番がこれ。
            float ignite = Mathf.Clamp01(Mathf.InverseLerp(0.35f, 1f, grown));
            float d = coreDiameter * Mathf.Lerp(startSizeRatio * 0.5f, 1f, ignite) * snap
                * Mathf.LerpUnclamped(1f, overchargeScaleGain, _overcharge);

            // 核は暴れない。中心が座っているから、外炎の揺れが「炎」に見える。
            _core.localScale = Vector3.one * d;

            ApplyColor(
                _coreRenderer,
                coreColor,
                coreGlow * Mathf.Lerp(0.15f, 1f, ignite) * Mathf.Lerp(1f, overchargeGlowGain, _overcharge));
        }

        if (_shellRenderer != null)
        {
            ApplyColor(
                _shellRenderer,
                flameColor,
                flameGlow * Mathf.Lerp(0.4f, 1f, eased) * Mathf.Lerp(1f, overchargeGlowGain, _overcharge));
        }
    }

    void UpdateLight(float t, float grown)
    {
        if (_light == null)
            return;

        // 灯りは<b>育ちで跳ねる。</b>時間で滑らかに上げると、詠唱全体が
        // ただ明るくなるだけになり、点火の一拍が画面に出ない。
        float lit = Mathf.Max(grown, Mathf.Clamp01(Mathf.InverseLerp(emberLastArrival, 1f, t)));

        // 弾から借りた灯りは<b>色を触らない。</b>発射後もそのまま飛んでいく灯りなので、
        // 詠唱中だけ色を振ると、撃った瞬間に色が戻って段差になる。
        if (_ownsLight)
            _light.color = Color.Lerp(flameColor, coreColor, lit * 0.65f);

        _light.intensity = lightMaxIntensity * lit * lit * Mathf.Lerp(1f, overchargeGlowGain, _overcharge);
        _light.range = Mathf.Lerp(1.2f, lightMaxRange, lit) * Mathf.Lerp(1f, 1.5f, _overcharge);
    }

    void UpdateStreaks(float t)
    {
        if (_streaks == null)
            return;

        // 輪を回し続ける。ドーナツ1枚を固定すると一平面からしか降ってこない。
        if (ringPrecessionDegreesPerSecond > 0.01f)
            _ringAngle += ringPrecessionDegreesPerSecond * Time.deltaTime;

        Quaternion ring =
            Quaternion.AngleAxis(_ringAngle, Vector3.up)
            * Quaternion.AngleAxis(58f, Vector3.right);

        // SetAnchor の mouthScale は「口の直径ぶんのスケール」で、実際の輪の半径は
        // SuctionShards.BaseRingRadius(0.5) × これ。欲しい半径から逆算して渡す。
        float radius = Mathf.Lerp(streakRadiusStart, streakRadiusEnd, Mathf.SmoothStep(0f, 1f, t));
        _streaks.SetAnchor(transform.position, ring, radius / SuctionShards.BaseRingRadius);

        // 溜まりきる直前で供給を絞る。最後まで全開で降らせると
        // 「集め終わった」瞬間が無いまま発射になり、点火が埋もれる。
        float open = 1f - Mathf.Clamp01(Mathf.InverseLerp(emberLastArrival, 1f, t)) * 0.8f;

        // スタミナを注いでいる間は供給を開け直す。絞ったまま膨らむと
        // 「材料も無いのに大きくなった」になり、火球の育ちに出所が無くなる ――
        // 溜め続ける＝もっと掻き集めている、として画面に出す。
        if (_overcharge > 0f)
            open = Mathf.Max(open, Mathf.Lerp(0.2f, 1f, _overcharge));

        _streaks.SetOpenAmount(open);
    }

    void ApplyColor(Renderer target, Color color, float gain)
    {
        if (target == null)
            return;

        // 加算合成の Unlit には _EmissionColor が無いので、
        // <b>ベース色そのもの</b>を 1 より上へ振って明るさを出す。
        // 発光だけで書くと一度も滲まず、「光っているつもりで光っていない」玉になる。
        float g = Mathf.Max(0f, gain);
        var hot = new Color(color.r * g, color.g * g, color.b * g, 1f);

        _mpb ??= new MaterialPropertyBlock();
        target.GetPropertyBlock(_mpb);
        _mpb.SetColor(BaseColorId, hot);
        _mpb.SetColor(ColorId, hot);
        _mpb.SetColor(EmissionColorId, hot);
        target.SetPropertyBlock(_mpb);
    }

    void OnDestroy()
    {
        // 落下中の筋は最後まで落ちきらせてから畳む。溜め球と一緒に消すと、
        // 宙を落ちている途中の筋が途切れて「描画が切れた」に見える。
        if (_streaks != null)
            _streaks.StopAndDestroyWhenEmpty();
        if (_streakHolder != null)
            Destroy(_streakHolder, 2.5f);

        // 溜まりきった状態で消えた＝発射。置き土産の閃光で、
        // 玉が消える瞬間と弾が生まれる瞬間を繋ぐ。
        if (flashOnRelease && _progress > 0.85f)
        {
            // 閃光は<b>消えた火球と同じ大きさ</b>から膨らませる。固定寸だと、
            // 溜めきった大玉が小さな閃光に置き換わって「しぼんだ」に見える。
            float diameter = shellDiameter * formedBodyScale
                * Mathf.LerpUnclamped(1f, overchargeScaleGain, _overcharge);

            FireBoltReleaseFlash.Play(
                transform.position, diameter, coreColor, coreGlow, releaseFlashScale);
        }

        if (_glowMaterial != null)
            Destroy(_glowMaterial);
    }

    /// <summary>
    /// プリミティブに最初から付いてくるコライダーを外す。
    ///
    /// <b>エディットモードでも呼ばれる。</b>デザイナーがプレハブをシーンへ置いて
    /// 見た目を詰めることがあり、そこで <see cref="Object.Destroy"/> を使うと
    /// 「Destroy may not be called from edit mode!」がコンソールを埋める。
    /// 実害は無いが、本物のエラーが埋もれるほうが高くつく。
    /// </summary>
    internal static void RemoveColliders(GameObject target)
    {
        foreach (Collider col in target.GetComponentsInChildren<Collider>(true))
        {
            // <b>先に無効化する。</b>Destroy はフレームの終わりまで実行されないので、
            // これが無いとコライダーは1フレームだけ生きたまま残る ――
            // 発射の閃光（FireBoltReleaseFlash）は弾が生まれた直後の
            // 目の前に湧くため、生まれたての弾が自分の閃光に当たって即死していた
            // （実測: 飛距離 0.15m で「環境に当たって消えた: FireBoltReleaseFlash」）。
            col.enabled = false;

            if (Application.isPlaying)
                Destroy(col);
            else
                DestroyImmediate(col);
        }
    }

    /// <summary>
    /// 加算合成のアンリット。<b>火は光なので、背景を隠さずに足すだけにする。</b>
    ///
    /// Lit で作ると影と反射を拾って「橙のプラスチック球」になる ――
    /// 自発光体が周りから照らされてはいけない。
    /// </summary>
    internal static Material BuildAdditiveMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Unlit/Color")
            ?? Shader.Find("Sprites/Default");

        var mat = new Material(shader) { name = "FireBoltGlowMat" };

        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 1f);      // Additive
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.One);
        mat.SetInt("_ZWrite", 0);
        mat.SetFloat("_AlphaClip", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.renderQueue = (int)RenderQueue.Transparent;

        return mat;
    }
}

/// <summary>
/// 発射の瞬間に1枚だけ残る閃光。膨らんで消える。
///
/// 溜め球は発射で Destroy されるので、そのままだと<b>白熱した玉が消えて
/// 別の場所に弾が湧く</b>という無関係な2つの出来事になる。1枚挟むと、
/// 溜まった物がそのまま前へ出ていったように読める。
///
/// 尺は数フレーム。長く出すと「弾けた」ではなく「広がった」になる。
/// </summary>
[DisallowMultipleComponent]
public sealed class FireBoltReleaseFlash : MonoBehaviour
{
    const float LifeSeconds = 0.16f;

    Material _material;
    float _from;
    float _to;
    float _startedAt;

    public static void Play(Vector3 position, float diameter, Color color, float gain, float scale)
    {
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "FireBoltReleaseFlash";
        FireBoltChargeVfx.RemoveColliders(sphere);

        sphere.transform.position = position;
        sphere.transform.localScale = Vector3.one * diameter;

        float g = Mathf.Max(1f, gain);
        Material mat = FireBoltChargeVfx.BuildAdditiveMaterial();
        var hot = new Color(color.r * g, color.g * g, color.b * g, 1f);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hot);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", hot);

        var renderer = sphere.GetComponent<Renderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var flash = sphere.AddComponent<FireBoltReleaseFlash>();
        flash._material = mat;
        flash._from = diameter;
        flash._to = diameter * Mathf.Max(1f, scale);
        flash._startedAt = Time.unscaledTime;
    }

    void Update()
    {
        // 実時間で消す（2026-10-21）。スケール時間だと、吸った瞬間の止め・スローで 0.16 秒が何秒にも伸び、
        // 直径 4m の白い球が吸い込みを丸ごと隠していた
        float u = (Time.unscaledTime - _startedAt) / LifeSeconds;
        if (u >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        // 出だしが一番速い曲線。等速で膨らむと風船になり、弾けたことにならない。
        float eased = 1f - (1f - u) * (1f - u);
        transform.localScale = Vector3.one * Mathf.Lerp(_from, _to, eased);

        if (_material != null && _material.HasProperty("_BaseColor"))
        {
            Color c = _material.GetColor("_BaseColor");
            c.a = 1f - eased;
            _material.SetColor("_BaseColor", c);
        }
    }

    void OnDestroy()
    {
        if (_material != null)
            Destroy(_material);
    }
}
