using UnityEngine;

/// <summary>
/// 溜めの見た目が<b>進行度そのもの</b>を必要とするときの受け口。
///
/// 既定の溜め球は「球をだんだん大きくする」だけなので、撃ち手側が
/// スケールと色を外から書けば足りていた。だが氷槍のように
/// <b>複数の部品が別々の時刻で動く</b>演出は、外からスケール1つでは表現できない ――
/// どのシャードがいつ吸われるかは、演出を持っている側にしか分からない。
///
/// そこで「撃ち手は 0〜1 の進行度だけ渡し、絵はプレハブ側が全部決める」に分ける。
/// この口を持つプレハブに対して、撃ち手はスケールも色も光量も<b>触らない</b>。
/// 二重に書くと、内部で組んだアニメーションが毎フレーム上書きされて潰れる。
/// </summary>
public interface IChargeProgressVfx
{
    /// <param name="progress01">溜めの進行（0=詠唱開始, 1=発射直前）。</param>
    void OnChargeProgress(float progress01);

    /// <summary>
    /// 基本詠唱を満たした<b>その先</b>、スタミナを払って伸ばしている量。
    ///
    /// <see cref="OnChargeProgress"/> と分けてあるのは、この2つが別の物語だから。
    /// 前者は「撃つ準備ができるまで」で、必ず 1 で終わる。後者は「どこまで注ぐか」で、
    /// 0 のまま終わってもよい。1本の 0〜1 に押し込むと、溜めない撃ち方をしたときに
    /// 演出が途中で切れたように見える。
    /// </summary>
    /// <param name="overcharge01">0=溜めていない, 1=上限まで溜めた。</param>
    void OnOvercharge(float overcharge01);
}

/// <summary>
/// アイススピアの詠唱演出 ―― 「氷のかけらが吸い寄せられ、そこから槍が形になる」。
///
/// <b>なぜ吸収シャードを先に出すのか。</b>
/// 槍がいきなり伸びるだけだと「出てきた」に見えて、溜めている時間の説明が付かない。
/// 周囲から材料が集まってくる絵を先に置くと、溜めの長さが<b>材料を集める時間</b>として
/// 読める ―― 待たされていることに理由が生まれる。
///
/// <b>槍の長さはシャードの吸収数で決める。</b>時間で直接伸ばさない。
/// 「かけらが1つ吸われるたびに槍が一段伸びる」を守ると、周囲の粒と中央の槍が
/// 因果でつながって見える。時間で別々に動かすと、同時に進むだけの無関係な2つになる。
///
/// <b>子オブジェクトは実行時に作る。</b>シャードは十数個あり、配置は乱数で散らす。
/// プレハブに並べて置くと数を変えるたびに手作業になるうえ、毎回同じ配置になって
/// 「決まった置物」に見えてしまう。
///
/// 撃ち手（<see cref="PlayerSkillChargeCastView"/> / WizardFireBoltAttack）は
/// <see cref="IChargeProgressVfx"/> 経由で進行度だけ渡す。位置合わせは撃ち手の担当。
/// </summary>
[DisallowMultipleComponent]
public sealed class IceSpearFormationVfx : MonoBehaviour, IChargeProgressVfx, IChargeStageVfx
{
    [Header("槍（中央で形成される本体）")]
    [Tooltip("つららのメッシュ。ローカル -Y 方向へ尖っている物を想定（Icicle_Set.fbx の Icicle_S_*）。")]
    [SerializeField] Mesh coreMesh;
    [SerializeField] Material coreMaterial;
    [Tooltip("完成時の槍の長さ（m）。メッシュ本来の長さに対する倍率ではなく実寸で指定する。")]
    [SerializeField, Min(0.05f)] float coreLength = 1.05f;
    [Tooltip("完成時の槍の太さ（m）。")]
    [SerializeField, Min(0.01f)] float coreThickness = 0.22f;
    [Tooltip("形成開始時の長さ比。0 にすると芯が消えて『どこに集まっているか』が見えなくなる。")]
    [SerializeField, Range(0f, 0.6f)] float coreStartLengthRatio = 0.12f;
    [Tooltip("槍が軸回りに回る速さ（度/秒）。回っていると『まだ固まっていない』ように見える。")]
    [SerializeField] float coreSpinDegreesPerSecond = 220f;

    [Header("吸収シャード")]
    [Tooltip("かけらのメッシュ候補。複数入れるとランダムに選ばれ、同じ形が並ばなくなる。")]
    [SerializeField] Mesh[] shardMeshes;
    [SerializeField] Material shardMaterial;
    [SerializeField, Range(3, 40)] int shardCount = 16;
    [Tooltip("かけらが湧く球殻の半径（m）。")]
    [SerializeField, Min(0.1f)] float spawnRadius = 0.95f;
    [SerializeField, Min(0.01f)] float shardSize = 0.13f;
    [Tooltip("1つのかけらが湧いてから吸い込まれ切るまでに使う進行度の幅。\n"
        + "大きくすると同時に飛んでいる数が増え、小さくすると1個ずつ順番に吸われる。")]
    [SerializeField, Range(0.05f, 0.8f)] float shardTravelWindow = 0.32f;
    [Tooltip("最後のかけらが吸われ終わる進行度。1 未満にして、発射前に槍が完成している間を作る。")]
    [SerializeField, Range(0.5f, 1f)] float shardLastArrival = 0.92f;

    [Header("スタミナ溜め（本数が増える）")]
    [Tooltip("溜めきったときに<b>周囲に浮かぶ</b>追加の槍の本数。中央の1本は別勘定。\n\n"
        + "杖の連射（PlayerStaffVolleySpell.maxVolleyCount）から1を引いた数に揃えること ――"
        + " 浮かんでいる本数と実際に飛ぶ本数が違うと、"
        + " 手元の絵が「これから何発来るか」の予告として機能しなくなる。")]
    [SerializeField, Range(0, 15)] int maxOverchargeSpears = 6;
    [Tooltip("溜め1周分（overcharge01 = 1）で増える控えの本数。\n\n"
        + "<b>PlayerStaffVolleySpell.maxVolleyCount - 1 と同じ値にすること。</b>"
        + " 溜め上限を消してあると overcharge01 は 1 を超えて伸びるので、"
        + " 表示できる本数（maxOverchargeSpears）はこれより多めにしておく ――"
        + " 足りなくなると、飛ぶ本数だけが先に増えて絵が追いつかなくなる。")]
    [SerializeField, Range(1, 15)] int spearsPerFullOvercharge = 6;


    [Tooltip("追加の槍が浮かぶ輪の半径（m）。")]
    [SerializeField, Min(0.05f)] float orbitRadius = 0.55f;

    [Tooltip("並べる輪を縦にどれだけ潰すか。1 で真円。\n\n"
        + "潰すと前後の重なりが出て奧行きは出るが、潰しすぎると"
        + "左右の槍が重なって何本あるのか数えられなくなる。")]
    [SerializeField, Range(0.3f, 1f)] float orbitVerticalSquash = 0.85f;

    [Tooltip("槍が1本増えるごとに輪を広げる割合。\n\n"
        + "本数が増えても輪の大きさが同じだと、間隔だけが詰まって重なる。"
        + " 輪のほうを広げれば、何本になっても同じ間隔で並ぶ。")]
    [SerializeField, Range(0f, 0.4f)] float orbitRadiusGrowthPerSpear = 0.12f;

    [Tooltip("槍ごとの前後のずらし幅（m）。\n\n"
        + "完全に同じ平面に並べると、重なったときに完全に重なる。"
        + " 奧行きを散らしておくと、側面から見ても別の槍だと分かる。")]
    [SerializeField, Range(0f, 0.4f)] float orbitDepthJitter = 0.14f;

    [Tooltip("追加の槍が中央の周りを回る速さ（度/秒）。")]
    [SerializeField] float orbitDegreesPerSecond = 120f;

    [Tooltip("追加の槍の大きさ比（中央の槍に対して）。1 より小さくして、"
        + "どれが主でどれが控えかを見て分かるようにする。")]
    [SerializeField, Range(0.2f, 1f)] float orbitSpearScale = 0.72f;

    [Header("光")]
    [SerializeField] Color iceColor = new(0.42f, 0.78f, 1f, 1f);

    [Tooltip("発光全体の倍率。詠唱中に画面が白とばむときはここを下げる。\n\n"
        + "<b>溜め表示は銃口――つまりカメラの目の前に出る。</b>"
        + " 離れて見てちょうどいい光量は、手元ではそのまま目潰しになる。")]
    [SerializeField, Range(0.2f, 2f)] float glowScale = 1f;
    [SerializeField, Min(0f)] float lightMaxIntensity = 3.4f;
    [SerializeField, Min(0f)] float lightMaxRange = 4.2f;

    [Header("形成の音")]
    [Tooltip("槍が1本組み上がるたびに鳴らす。空なら無音。\n\n"
        + "<b>溜めの手応えはこの音でしか作れない。</b>ループ音だけだと"
        + "「押しっぱなしで何かが鳴っている」で終わり、1本ぶんのスタミナを"
        + "払い切ったことが耳に返らない。短く硬い音（氷が固まる／噛み合う音）が向く。")]
    [SerializeField] AudioClip spearFormedClip;
    [SerializeField, Range(0f, 1f)] float spearFormedVolume = 0.7f;

    [Tooltip("本数が増えるほどピッチを上げる。積み上がっている感じが出て、"
        + "何本目かを見ずに数えられるようになる。")]
    [SerializeField, Range(0.85f, 1.3f)] float spearFormedPitchStart = 0.92f;
    [SerializeField, Range(0.9f, 2f)] float spearFormedPitchEnd = 1.35f;
    [Tooltip("槍が融合して大槍になる瞬間の音。空なら spearFormedClip を低いピッチで代用する。\n\n"
        + "<b>融合は溜めの終着点なので、本数が増える音とは別の音が要る。</b>"
        + " 同じ音を高いピッチで鳴らすと『6本目ができた』と区別がつかない。")]
    [SerializeField] AudioClip fusedStageClip;
    [SerializeField, Range(0f, 1f)] float fusedStageVolume = 0.9f;

    [Tooltip("融合で大槍の寸法になりきるまでの秒数。\n\n"
        + "0 にすると一瞬で入れ替わるので『別の物が出た』に読める。"
        + " 短く伸びると『5本が1本になった』になるが、長すぎると発射までに組み終わらない。")]
    [SerializeField, Range(0f, 0.6f)] float fusedBlendSeconds = 0.14f;

    [Tooltip("融合した大槍を<b>手元に出すときの</b>大きさの上限倍率。\n\n"
        + "飛んでいく槍は IceSpearFusion.StageScaleMultiplier のまま（等倍）だが、"
        + "溜め表示は銃口に出るのでカメラから 1m も離れていない ――"
        + " 同じ倍率で出すと画面が槍で埋まり、敵も地面も見えなくなる。\n\n"
        + "<b>ここだけは意図的に式を分けている。</b>予告として大事なのは"
        + "『融合した』が一目で分かることで、寸法が1:1 であることではない。")]
    [SerializeField, Range(1f, 6f)] float fusedFormationScaleCap = 2.2f;


    [Header("冷気")]
    [Tooltip("ON: 中央へ流れ込む冷気の粒を実行時に生成する。")]
    [SerializeField] bool spawnMist = true;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    /// <summary>かけら1個ぶんの状態。位置も向きも進行度から毎回解き直すので、速度は持たない。</summary>
    struct Shard
    {
        public Transform transform;
        public Renderer renderer;
        public Vector3 origin;      // 湧いた位置（ローカル）
        public Vector3 spinAxis;
        public float spinSpeed;
        public float startProgress; // この進行度から動き出す
        public float scale;
    }

    /// <summary>溜めで増える控えの槍1本。中央が完成した後に、外周へ1本ずつ湧く。</summary>
    struct OrbitSpear
    {
        public Transform pivot;
        public Transform mesh;
        public Renderer renderer;
        /// <summary>均等割りからのずらし。完全な等間隔だと機械的に並んで「置物」に見える。</summary>
        public float angleJitterDegrees;
        /// <summary>前後のずらし（m）。同じ平面に並べると、重なったときに完全に重なる。</summary>
        public float depthOffset;
    }

    Shard[] _shards;
    OrbitSpear[] _orbitSpears;
    float _overcharge;
    int _lastSpearCount;
    /// <summary>直前の大槍本数。融合の瞬間を拾って音を鳴らすため。</summary>
    int _lastFusedCount;

    /// <summary>融合の渡り具合（0＝細槍のまま, 1＝大槍の寸法）。一瞬で差し替えないための補間。</summary>
    float _fusedBlend01;

    /// <summary>
    /// 敵の呪文が直接渡してきた溜め段階。負なら「指定無し」で、
    /// 杖のスタミナ溜め（<see cref="_overcharge"/>）から本数を解く。
    /// </summary>
    float _stageOverride = -1f;
    /// <summary>
    /// この詠唱の輪の初期位相（度）。詠唱ごとに乱す。
    /// 固定だと、同じ技を2回撃ったときに全く同じ絵になって
    /// 「形成している」ではなく「アニメーションが再生された」に見える。
    /// </summary>
    float _orbitPhaseDegrees;


    Transform _coreMeshTransform;
    Renderer _coreRenderer;
    /// <summary>
    /// メッシュ本来の寸法を 1m に均す係数。これを噛ませないと
    /// <see cref="coreLength"/> がメッシュの長さ次第で意味を変えてしまい、
    /// つららの種類を差し替えるたびに数値を取り直すことになる。
    /// </summary>
    Vector3 _coreNormalize = Vector3.one;
    Light _light;
    ParticleSystem _mist;
    MaterialPropertyBlock _mpb;
    float _progress;
    bool _built;

    void Awake() => Build();

    void OnDestroy()
    {
        // 実行時に作ったマテリアルは自分で始末する。MPB で色を書いているので
        // マテリアル自体の複製は起きないが、霧だけは専用マテリアルを持つ。
        if (_mist != null)
        {
            var r = _mist.GetComponent<ParticleSystemRenderer>();
            if (r != null && r.material != null && !Application.isEditor)
                Destroy(r.material);
        }
    }

    public void OnChargeProgress(float progress01)
    {
        if (!_built)
            Build();

        _progress = Mathf.Clamp01(progress01);
        Apply();
    }

    /// <summary>
    /// 溜めたぶん、控えの槍が外周に増える。
    /// <b>中央の槍は太らせない。</b>氷の溜めが買うのは大きさではなく本数で、
    /// ここで中央まで育てると火の肥大化と見分けが付かなくなる。
    /// </summary>
    public void OnOvercharge(float overcharge01)
    {
        if (!_built)
            Build();

        // 上限を消した杖では 1 を超える。本数の式は撃つ側と揃えてあるので、
        // ここで丸めると「飛ぶのに浮かんでいない槍」が出る。
        _overcharge = Mathf.Max(0f, overcharge01);
        Apply();
    }

    /// <summary>
    /// 溜め段階を直接指定された。敵の呪文が「最初から一段階溜まった状態」で撃つための口。
    ///
    /// スタミナ溜め（<see cref="OnOvercharge"/>）と別系統にしてあるのは、敵がスタミナを払わないから。
    /// 本数の式に無理に訳すと、段1を出したいだけなのに
    /// 「控えの槍が6本浮いている」が付いてくる。
    /// </summary>
    /// <summary>
    /// 浮かべる槍の本数を直接指定する（敵の一斉射: 小さい槍を何本か撃つ呪文）。
    /// 1 で中央の 1 本だけ、3 で中央＋周りに 2 本。小数は「組みかけの 1 本」として見せる。
    /// 段階指定（<see cref="OnChargeStages"/>）は解除する ―― 一斉射は融合しない。
    /// </summary>
    public void SetFormationSpearCount(float spears)
    {
        if (!_built)
            Build();

        _stageOverride = -1f;
        _overcharge = Mathf.Max(0f, spears - 1f) / Mathf.Max(1, spearsPerFullOvercharge);
        Apply();
    }

    public void OnChargeStages(float stages)
    {
        if (!_built)
            Build();

        _stageOverride = Mathf.Max(0f, stages);
        Apply();
    }

    /// <summary>この詠唱で出る弾の内訳。手元の絵と飛ぶ弾を同じ1つの答えから作るための型。</summary>
    struct FormationShape
    {
        public int fused;      // 大槍の本数
        public int normals;    // 細槍の本数
        public float partial;  // 組みかけの形成度（0 なら無し）

        /// <summary>完成している槍の本数（大槍を融合前の本数に戻して数える）。音の段数に使う。</summary>
        public int CompletedSpears => fused * IceSpearFusion.SpearsPerStage + normals;

        /// <summary>実際に出す槍の個数（組みかけを含む）。</summary>
        public int Total => fused + normals + (partial > 0f ? 1 : 0);
    }

    /// <summary>
    /// いま何が浮かんでいるべきか。
    ///
    /// <b>本数の式は撃つ側（<see cref="PlayerStaffVolleySpell"/>）と完全に同じにする。</b>
    /// 丸め方が違うだけで途中の溜め量で1本ずれる ――
    /// 手元に7本浮かんでいるのに6本しか飛ばない、が起きる。
    /// </summary>
    FormationShape ResolveShape()
    {
        // 敵の呪文から段階を直接言われている場合。
        if (_stageOverride >= 0f)
        {
            int stages = Mathf.FloorToInt(_stageOverride + 1e-4f);
            return new FormationShape
            {
                fused = stages,
                // 段0 は「素撃ちの1本」。ここを 0 にすると中央の槍が消える。
                normals = stages > 0 ? 0 : 1,
                partial = 0f,
            };
        }

        int poolSize = _orbitSpears != null ? _orbitSpears.Length : 0;
        float progress = _overcharge * Mathf.Max(1, spearsPerFullOvercharge);
        int complete = Mathf.Clamp(Mathf.FloorToInt(progress + 1e-4f), 0, poolSize);

        // 組みかけの1本。<b>これも飛ぶ</b>ので、必ず見せる ――
        // 見えていない物が飛ぶのも、見えている物が飛ばないのも、どちらも予告の嘘になる。
        float partial = complete >= poolSize
            ? 0f
            : Mathf.Clamp01(progress - complete);

        // 中央の1本を含む完成本数を、融合の単位で割る。
        int total = 1 + complete;
        return new FormationShape
        {
            fused = IceSpearFusion.ResolveFusedCount(total),
            normals = IceSpearFusion.ResolveRemainderCount(total),
            partial = partial,
        };
    }

    /// <summary>
    /// 本数が増えた・融合した瞬間の音と、大槍へ渡る補間を進める。
    ///
    /// 融合を補間するのは、一フレームで差し替えると「5本が1本になった」ではなく
    /// 「別の物が出た」に見えるため。短くていいが、ゼロにはできない。
    /// </summary>
    void TickFusion(in FormationShape shape, float dt)
    {
        int completed = shape.CompletedSpears;
        if (completed > _lastSpearCount)
            PlaySpearFormed(completed);
        _lastSpearCount = completed;

        if (shape.fused > _lastFusedCount)
            PlayFusion();
        _lastFusedCount = shape.fused;

        float target = shape.fused > 0 ? 1f : 0f;
        _fusedBlend01 = fusedBlendSeconds <= 0.001f
            ? target
            : Mathf.MoveTowards(_fusedBlend01, target, dt / fusedBlendSeconds);
    }

    /// <summary>融合の音。専用クリップが無ければ、形成音を低いピッチで重く鳴らす。</summary>
    void PlayFusion()
    {
        AudioClip clip = fusedStageClip != null ? fusedStageClip : spearFormedClip;
        if (clip == null)
            return;

        float pitch = fusedStageClip != null ? 1f : spearFormedPitchStart * 0.65f;
        CombatOneShotAudio.PlayAtPoint(clip, transform.position, fusedStageVolume, pitch, pitch);
    }

    /// <summary>融合ぶんの大きさ倍率。飛ぶ弾と同じ値を使う（手元と弾の太さが違ったら予告にならない）。</summary>
    /// <summary>
    /// 融合ぶんの大きさ倍率（<b>手元の表示用</b>）。
    ///
    /// 飛ぶ槍は <see cref="IceSpearFusion.StageScaleMultiplier"/> のままだが、
    /// ここだけは <see cref="fusedFormationScaleCap"/> で頭打ちにする ――
    /// 溜め表示は銃口、つまりカメラの目の前に出るので、
    /// 等倍で出すと画面が槍で埋まり、敵も地面も見えなくなる。
    ///
    /// 予告として守るべきなのは『融合した』が一目で分かることで、
    /// 寸法が 1:1 であることではない。
    /// </summary>
    float ResolveFusedScale() =>
        Mathf.LerpUnclamped(
            1f,
            Mathf.Min(IceSpearFusion.StageScaleMultiplier, fusedFormationScaleCap),
            _fusedBlend01);


    void Update()
    {
        // 溜めの進行が止まっていても回転だけは進める。完全に静止すると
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

        BuildCore();
        BuildShards();
        BuildOrbitSpears();
        BuildLight();

        if (spawnMist)
            BuildMist();

        Apply();
    }

    void BuildCore()
    {
        if (coreMesh == null)
            return;

        // メッシュは -Y へ尖っている前提。長さは Y、太さは X/Z の大きいほうで測る。
        Vector3 size = coreMesh.bounds.size;
        _coreNormalize = new Vector3(
            1f / Mathf.Max(0.001f, Mathf.Max(size.x, size.z)),
            1f / Mathf.Max(0.001f, size.y),
            1f / Mathf.Max(0.001f, Mathf.Max(size.x, size.z)));

        var pivot = new GameObject("Core");
        pivot.transform.SetParent(transform, false);
        _coreMeshTransform = pivot.transform;

        var meshGo = new GameObject("CoreMesh");
        meshGo.transform.SetParent(pivot.transform, false);
        // つららは -Y へ尖っている。銃口から前（+Z）へ突き出すために倒す。
        meshGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        meshGo.AddComponent<MeshFilter>().sharedMesh = coreMesh;
        _coreRenderer = meshGo.AddComponent<MeshRenderer>();
        _coreRenderer.sharedMaterial = coreMaterial;
        _coreRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _coreRenderer.receiveShadows = false;
    }

    void BuildShards()
    {
        int count = Mathf.Max(1, shardCount);
        _shards = new Shard[count];

        var shardRoot = new GameObject("Shards");
        shardRoot.transform.SetParent(transform, false);

        // 乱数は固定シードにしない。同じ技を2回撃ったときに同じ配置だと、
        // 2回目から「アニメーション」に見えてしまう。
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject("Shard_" + i);
            go.transform.SetParent(shardRoot.transform, false);

            Mesh mesh = PickShardMesh(i);
            if (mesh != null)
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = shardMaterial != null ? shardMaterial : coreMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                _shards[i].renderer = mr;
            }

            // 球殻に均す。完全な乱数だと固まって湧く回が出るので、
            // 黄金角で経度を送りながら緯度だけ乱す。
            float golden = i * 2.39996323f;
            float y = Mathf.Lerp(-0.75f, 0.85f, (i + Random.value) / count);
            float ring = Mathf.Sqrt(Mathf.Max(0.02f, 1f - y * y));
            Vector3 dir = new(Mathf.Cos(golden) * ring, y, Mathf.Sin(golden) * ring);

            _shards[i].transform = go.transform;
            _shards[i].origin = dir.normalized * spawnRadius * Random.Range(0.75f, 1.15f);
            _shards[i].spinAxis = Random.onUnitSphere;
            _shards[i].spinSpeed = Random.Range(180f, 520f) * (Random.value < 0.5f ? -1f : 1f);
            _shards[i].scale = shardSize * Random.Range(0.65f, 1.35f);
            // 到着時刻をばらす。全部同時に着くと「一斉に消えた」になり、
            // 槍が段階的に伸びる因果が見えない。
            _shards[i].startProgress = Mathf.Lerp(0f, shardLastArrival - shardTravelWindow, i / (float)count)
                + Random.Range(-0.03f, 0.03f);
        }
    }

    Mesh PickShardMesh(int index)
    {
        if (shardMeshes == null || shardMeshes.Length == 0)
            return coreMesh;

        // まず全種を一巡させてから乱数。少数個のときに1種類しか出ない事故を防ぐ。
        Mesh picked = shardMeshes[index < shardMeshes.Length
            ? index
            : Random.Range(0, shardMeshes.Length)];

        return picked != null ? picked : coreMesh;
    }

    /// <summary>
    /// 控えの槍を作り置きする。溜め中に <c>Instantiate</c> すると、
    /// 本数が増えるたびに1フレーム引っかかる ―― 溜めの一番気持ちいい所で毎回止まる。
    /// 作っておいて出し入れするだけにする。
    /// </summary>
    /// <summary>
    /// 控えの槍を作り置きする。溜め中に <c>Instantiate</c> すると、
    /// 本数が増えるたびに1フレーム引っかかる ―― 溜めの一番気持ちいい所で毎回止まる。
    /// 作っておいて出し入れするだけにする。
    ///
    /// <b>並べる角度はここで決めない。</b>プールの番号で均等割りすると、
    /// プール 15 本に対して 3 本しか出ていないときに
    /// 0°/24°/48° と<b>片側に固まって重なる</b>。
    /// 実際に出している本数で割るので、描画側（<see cref="UpdateOrbitSpears"/>）の仕事にする。
    /// </summary>
    void BuildOrbitSpears()
    {
        int count = Mathf.Max(0, maxOverchargeSpears);
        _orbitSpears = new OrbitSpear[count];

        // 詠唱ごとに輪を回しておく。どこから始まるかが毎回違うだけで、
        // 同じ形成でも「その場で組み上がっている」に見える。
        _orbitPhaseDegrees = Random.Range(0f, 360f);

        if (count == 0 || coreMesh == null)
            return;

        var root = new GameObject("OrbitSpears");
        root.transform.SetParent(transform, false);

        for (int i = 0; i < count; i++)
        {
            var pivot = new GameObject("OrbitSpear_" + i);
            pivot.transform.SetParent(root.transform, false);

            var meshGo = new GameObject("Mesh");
            meshGo.transform.SetParent(pivot.transform, false);
            meshGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            meshGo.AddComponent<MeshFilter>().sharedMesh = coreMesh;

            Renderer mr = meshGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = coreMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            _orbitSpears[i].pivot = pivot.transform;
            _orbitSpears[i].mesh = meshGo.transform;
            _orbitSpears[i].renderer = mr;
            // 均等割りからのずらしと奧行き。乱数は控えめにする ――
            // 大きく振ると、重ならないために均等割りした意味が消える。
            _orbitSpears[i].angleJitterDegrees = Random.Range(-1f, 1f);
            _orbitSpears[i].depthOffset = Random.Range(-1f, 1f);

            pivot.SetActive(false);
        }
    }

    void BuildLight()
    {
        var go = new GameObject("FormationLight");
        go.transform.SetParent(transform, false);
        _light = go.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = iceColor;
        _light.shadows = LightShadows.None;
        _light.intensity = 0f;
        _light.range = 1f;
    }

    void BuildMist()
    {
        var go = new GameObject("FrostMist");
        go.transform.SetParent(transform, false);

        _mist = go.AddComponent<ParticleSystem>();
        _mist.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = _mist.main;
        main.loop = true;
        main.startLifetime = 0.5f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.07f);
        main.startColor = new ParticleSystem.MinMaxGradient(iceColor);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 90;
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = _mist.emission;
        emission.rateOverTime = 55f;

        // 球殻の内向きに湧かせ、Velocity over Lifetime で中心へ引く。
        ParticleSystem.ShapeModule shape = _mist.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = spawnRadius * 0.85f;
        shape.radiusThickness = 0.35f;

        ParticleSystem.VelocityOverLifetimeModule vel = _mist.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.radial = new ParticleSystem.MinMaxCurve(-2.4f, -0.9f);
        // 軌道速度の3軸は<b>同じモード</b>で揃える必要がある。
        // Y だけ TwoConstants にすると X/Z が定数モードのまま残り、
        // Unity が "curves must all be in the same mode" を吐いて設定が通らない。
        vel.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.orbitalY = new ParticleSystem.MinMaxCurve(0.6f, 1.8f);
        vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);

        ParticleSystem.SizeOverLifetimeModule size = _mist.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.1f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.06f;
        renderer.lengthScale = 2.2f;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        // 丸い光の共有材質。以前は絵の無い不透明の材質を毎回作っていて、細長い四角に見えていた（材質も溜めのたびに増えていた）。
        renderer.sharedMaterial = VfxSoftParticle.SharedAdditive;

        _mist.Play(true);
    }

    // ------------------------------------------------------------------
    // 毎フレームの絵作り
    // ------------------------------------------------------------------

    void Apply()
    {
        float t = _progress;
        float dt = Time.deltaTime;
        int absorbed = 0;

        if (_shards != null)
        {
            for (int i = 0; i < _shards.Length; i++)
            {
                ref Shard s = ref _shards[i];
                if (s.transform == null)
                    continue;

                float local = Mathf.InverseLerp(
                    s.startProgress,
                    s.startProgress + shardTravelWindow,
                    t);

                if (local >= 1f)
                {
                    absorbed++;
                    if (s.transform.gameObject.activeSelf)
                        s.transform.gameObject.SetActive(false);
                    continue;
                }

                if (local <= 0f)
                {
                    if (s.transform.gameObject.activeSelf)
                        s.transform.gameObject.SetActive(false);
                    continue;
                }

                if (!s.transform.gameObject.activeSelf)
                    s.transform.gameObject.SetActive(true);

                // 中心に近いほど速い。等速で寄せると「引かれている」に見えない。
                float pull = local * local;
                s.transform.localPosition = Vector3.Lerp(s.origin, Vector3.zero, pull);
                s.transform.Rotate(s.spinAxis, s.spinSpeed * dt, Space.Self);

                // 湧いた直後に膨らみ、吸われる直前で潰れる。
                float pop = Mathf.Clamp01(local / 0.18f);
                float shrink = 1f - Mathf.Clamp01((local - 0.7f) / 0.3f);
                s.transform.localScale = Vector3.one * (s.scale * pop * shrink);

                ApplyColor(s.renderer, Mathf.Lerp(1f, 2.2f, local));
            }
        }

        // 内訳を<b>先に1回だけ</b>解く。中央の槍と控えの槍が別々に数えると、
        // 融合したフレームだけ中央と外周の辻褄が合わない回が出る。
        FormationShape shape = ResolveShape();
        TickFusion(in shape, dt);

        UpdateCore(t, absorbed, dt, shape.fused > 0 ? ResolveFusedScale() : 1f);
        UpdateOrbitSpears(dt, in shape);
        UpdateLight(t);
    }

    /// <summary>
    /// 控えの槍を溜め量ぶんだけ出す。完成した本数は<b>1本ずつ</b>増え、
    /// その先頭にだけ<b>組みかけの1本</b>が細い姿で並ぶ。
    ///
    /// 組みかけを見せるのは、それも撃たれるから ――
    /// 見えていない物が飛ぶのも、見えている物が飛ばないのも、どちらも予告の嘘になる。
    /// 完成ぶんを連続的に膨らませない（＝半端な太さの槍を何本も出さない）のは、
    /// 「何発来るか」を数えられなくなるため。数えられる本数＋育ちかけ1本、が上限。
    /// </summary>
    /// <summary>
    /// 控えの槍を内訳ぶんだけ出す。中央の1本は別勘定なので、ここに並ぶのは「2本目以降」。
    ///
    /// 並び順は<b>大槍 → 細槍 → 組みかけ</b>で、撃つ順と揃えてある ――
    /// 浮かんでいる順に飛んでいくので、手元を見ていれば次に何が来るか分かる。
    /// </summary>
    /// <summary>
    /// 控えの槍を内訳ぶんだけ出す。中央の1本は別勘定なので、ここに並ぶのは「2本目以降」。
    ///
    /// 並び順は<b>大槍 → 細槍 → 組みかけ</b>で、撃つ順と揃えてある ――
    /// 浮かんでいる順に飛んでいくので、手元を見ていれば次に何が来るか分かる。
    ///
    /// <b>角度は「いま出している本数」で割る。</b>プールの番号で割ると、
    /// 15 本のプールに対して 3 本しか出ていないときに片側に固まって重なる。
    /// 本数に応じて輪も広げるので、何本になっても間隔が詰まらない。
    /// </summary>
    void UpdateOrbitSpears(float dt, in FormationShape shape)
    {
        if (_orbitSpears == null || _orbitSpears.Length == 0)
            return;

        int wanted = Mathf.Clamp(shape.Total - 1, 0, _orbitSpears.Length);
        if (wanted <= 0)
        {
            for (int i = 0; i < _orbitSpears.Length; i++)
                if (_orbitSpears[i].pivot != null && _orbitSpears[i].pivot.gameObject.activeSelf)
                    _orbitSpears[i].pivot.gameObject.SetActive(false);
            return;
        }

        float spin = Time.time * orbitDegreesPerSecond + _orbitPhaseDegrees;
        float slotDegrees = 360f / wanted;
        // 本数が増えたぶんだけ輪を広げる。広げないと間隔だけが詰まって重なる。
        float radius = orbitRadius * (1f + orbitRadiusGrowthPerSpear * Mathf.Max(0, wanted - 1));
        float fusedScale = ResolveFusedScale();

        for (int i = 0; i < _orbitSpears.Length; i++)
        {
            ref OrbitSpear s = ref _orbitSpears[i];
            if (s.pivot == null)
                continue;

            bool on = i < wanted;
            if (s.pivot.gameObject.activeSelf != on)
                s.pivot.gameObject.SetActive(on);
            if (!on)
                continue;

            // 中央が先頭の1本目なので、1 を足して待列の何番目かを出す。
            int queueIndex = i + 1;
            bool isFused = queueIndex < shape.fused;
            bool isNormal = !isFused && queueIndex < shape.fused + shape.normals;
            bool forming = !isFused && !isNormal && shape.partial > 0f;

            // 均等割り＋控えめの乱数。乱数は隔てる角度の 18% までに限る ――
            // これ以上振ると、重ならないために均等割りした意味が消える。
            float angle = (spin + slotDegrees * i + s.angleJitterDegrees * slotDegrees * 0.18f)
                * Mathf.Deg2Rad;

            s.pivot.localPosition = new Vector3(
                Mathf.Cos(angle) * radius,
                Mathf.Sin(angle) * radius * orbitVerticalSquash,
                s.depthOffset * orbitDepthJitter);

            // 大槍は飛ぶ弾と同じ倍率で太る。組みかけは細さで「まだ育っていない」を出す ――
            // 倍率の式は撃つ側（PlayerStaffVolleySpell.PartialMinScale）と共有する。
            float grow = isFused
                ? fusedScale
                : forming
                    ? Mathf.Lerp(PlayerStaffVolleySpell.PartialMinScale, 1f, shape.partial)
                    : 1f;

            if (s.mesh != null)
            {
                float scale = orbitSpearScale * grow;
                s.mesh.localScale = new Vector3(
                    coreThickness * scale * _coreNormalize.x,
                    coreLength * scale * _coreNormalize.y,
                    coreThickness * scale * _coreNormalize.z);
            }

            // 大槍は少しだけ明るく、組みかけは暗く。差が読めれば十分で、
            // ここを強くすると溜めている間じゅう画面が白くなる。
            float gain = Mathf.Lerp(1.2f, 2f, Mathf.Clamp01(_overcharge));
            if (isFused)
                gain *= 1.15f;
            else if (forming)
                gain *= Mathf.Lerp(0.45f, 1f, shape.partial);

            ApplyColor(s.renderer, gain);
        }
    }

    /// <param name="fusedScale">融合ぶんの寸法倍率。1 なら細槍のまま。</param>
    void UpdateCore(float t, int absorbed, float dt, float fusedScale)
    {
        if (_coreMeshTransform == null)
            return;

        // 長さは「吸った数」で決める。時間で伸ばすと粒と無関係に育って見える。
        int total = _shards != null ? Mathf.Max(1, _shards.Length) : 1;
        float grown = Mathf.Clamp01(absorbed / (float)total);

        // 最後のひと押し。全部吸い終わってから発射までの間に一段締まる。
        float settle = Mathf.InverseLerp(shardLastArrival, 1f, t);
        float snap = 1f + 0.06f * Mathf.Sin(settle * Mathf.PI);

        float lengthRatio = Mathf.Lerp(coreStartLengthRatio, 1f, grown) * snap;
        float girthRatio = Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, grown));

        // 融合したら長さも太さも同じ倍率で伸びる。飛ぶ弾は一様に拡大されるので、
        // ここで片方だけ伸ばすと手元と弾の形が変わる。
        lengthRatio *= fusedScale;
        girthRatio *= fusedScale;

        _coreMeshTransform.localScale = Vector3.one;
        Transform meshT = _coreMeshTransform.childCount > 0 ? _coreMeshTransform.GetChild(0) : null;
        if (meshT != null)
        {
            // メッシュは -90° 倒してあるので、長さはローカル Y、太さが X/Z。
            meshT.localScale = new Vector3(
                coreThickness * girthRatio * _coreNormalize.x,
                coreLength * lengthRatio * _coreNormalize.y,
                coreThickness * girthRatio * _coreNormalize.z);
        }

        _coreMeshTransform.Rotate(Vector3.forward, coreSpinDegreesPerSecond * dt, Space.Self);

        // 融合した中央はそれだけ強く光らせる。大きさだけでなく光量でも格を返す。
        // 融合した中央は少しだけ強く光らせる。大きさでもう十分伝わっているので、
        // ここを上げると、大槍ができた瞬間に画面が白とばす。
        float emission = Mathf.Lerp(1f, 2.8f, Mathf.Max(grown, t)) * Mathf.LerpUnclamped(1f, 1.2f, _fusedBlend01);
        ApplyColor(_coreRenderer, emission);
    }

    /// <param name="index">組み上がった控えの本数（1本目で 1）。ピッチを上げていく段数に使う。</param>
    void PlaySpearFormed(int index)
    {
        if (spearFormedClip == null || _orbitSpears == null || _orbitSpears.Length == 0)
            return;

        float step = _orbitSpears.Length <= 1
            ? 1f
            : (index - 1) / (float)(_orbitSpears.Length - 1);

        float pitch = Mathf.Lerp(spearFormedPitchStart, spearFormedPitchEnd, Mathf.Clamp01(step));

        // 溜め球の位置で鳴らす。プレイヤーの足元で鳴らすと、頭上で組んでいる絵と離れる。
        CombatOneShotAudio.PlayAtPoint(
            spearFormedClip, transform.position, spearFormedVolume, pitch, pitch);
    }

    void UpdateLight(float t)
    {
        if (_light == null)
            return;

        float eased = t * t * (3f - 2f * t);
        _light.color = iceColor;

        // 溜めた本数ぶん明るくなるが、<b>上がり幅は控えめにする</b>。
        // この光は銃口 ―― カメラの目の前で光るので、
        // 離れて見てちょうどいい強さにすると詠唱中はずっと目潰しになる。
        float glow = Mathf.Max(0f, glowScale);
        _light.intensity = Mathf.Lerp(0.4f, lightMaxIntensity, eased)
            * Mathf.Lerp(1f, 1.25f, Mathf.Clamp01(_overcharge)) * glow;
        _light.range = Mathf.Lerp(1.1f, lightMaxRange, eased)
            * Mathf.Lerp(1f, 1.25f, Mathf.Clamp01(_overcharge));

        if (_mist != null)
        {
            ParticleSystem.EmissionModule emission = _mist.emission;
            emission.rateOverTime = Mathf.Lerp(55f, 110f, Mathf.Clamp01(_overcharge));
        }
    }

    /// <param name="emissionGain">
    /// 発光の強さ。<see cref="glowScale"/> をここで<b>一括で</b>掛ける ――
    /// 呼び出し側で掛け忘れると、下げたはずのノブで一部だけが明るいまま残る。
    /// </param>
    void ApplyColor(Renderer target, float emissionGain)
    {
        if (target == null)
            return;

        _mpb ??= new MaterialPropertyBlock();
        target.GetPropertyBlock(_mpb);
        _mpb.SetColor(BaseColorId, iceColor);
        _mpb.SetColor(ColorId, iceColor);
        _mpb.SetColor(EmissionColorId, iceColor * (emissionGain * Mathf.Max(0f, glowScale)));
        target.SetPropertyBlock(_mpb);
    }
}
