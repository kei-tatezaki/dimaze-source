using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 魔法壁。光る魔力の膜で、<b>壁いっぱいの魔法陣</b>が真ん中にある。
///
/// <list type="bullet">
/// <item>普通の壁と同じく、人も敵も通さない。魔法は跳ね返さず、普通の壁として止まる（2026-10-14 自分「反射は強すぎる」）。</item>
/// <item><b>耐久 8</b>。属性鉱石と同じ削り方（<see cref="IOreHittable"/>。剣 2 / 拳 1 / アイススピア 1 / 火球・剣気・杖 0 / 敵の攻撃 1）。
///   削れるほど水色から赤へ変わり、残り 3 で真っ赤に速く明滅する。0 で割れて飛び散る（技は付かない）。</item>
/// <item><b>ドレインホールで魔法陣を吸うと、壁はバラバラになって口へ吸い込まれる。</b>
///   吸った人は魔法壁を出す技を得る（<see cref="EnemySkillRewardOnDeath"/> の skillReward に持たせる）。</item>
/// </list>
///
/// 吸った瞬間はドレインホールの「飲んだ」演出（音・ヒットストップ・塊の引き戻し・奪取）をそのまま使う。
/// 壁専用の演出を別に作ると、敵の魔法を吸ったときと手応えがずれて、同じ行為に見えなくなる。
///
/// 見た目の部品（膜・当たり・経路の遮断）は自前で組む。置くのはこの部品だけでよい。
/// 足元（床の高さ）が原点、+Z が壁の正面（どちらの面も同じ働き）。
/// </summary>
[DisallowMultipleComponent]
public sealed class MagicWall : MonoBehaviour, IOreHittable
{
    [Header("形")]
    [Tooltip("壁の幅と高さ（m）。通路の口に合わせる。強制戦闘部屋の封印は 3.2 × 3。")]
    [SerializeField] Vector2 size = new Vector2(3.2f, 3f);

    [Tooltip("壁の厚み（m）。当たりの厚み。見た目は薄い膜。")]
    [SerializeField, Min(0.05f)] float thickness = 0.3f;

    [Tooltip("膜の材質（RogueAI/Gimmick/MagicWall）。")]
    [SerializeField] Material wallMaterial;

    [Header("耐久（2026-10-14）")]
    [Tooltip("耐久。属性鉱石と同じ削り量で減る（剣 2 / 拳 1 / アイススピア 1 / 火球・剣気・杖 0 / 敵の攻撃 1）。")]
    [SerializeField, Min(1)] int durability = 8;

    [Tooltip("当たりの厚み（m）。見た目の膜は薄いまま、当たりだけ厚くして、突進やノックバックで抜けないようにする。")]
    [SerializeField, Min(0.1f)] float collisionThickness = 0.6f;

    [Tooltip("壊れそうなときの色（膜・紋様・縁）。残りの割合に合わせて元の色から寄せる。")]
    [SerializeField, ColorUsage(true, true)] Color dangerColor = new Color(0.85f, 0.1f, 0.12f, 1f);
    [SerializeField, ColorUsage(true, true)] Color dangerLineColor = new Color(2.4f, 0.45f, 0.35f, 1f);
    [SerializeField, ColorUsage(true, true)] Color dangerEdgeColor = new Color(3.2f, 0.6f, 0.4f, 1f);

    /// <summary>敵の攻撃（弾・近接）1 発の削り量。</summary>
    public const int EnemyAttackChip = 1;

    [Header("魔法陣")]
    [Tooltip("真ん中に出す魔法陣。<b>吸えるものの印</b>。大きさは壁に合わせて実行時に決める（設定の radius は使わない）。")]
    [SerializeField] MagicCircleStyle circleStyle;

    [Tooltip("魔法陣の大きさ。壁の短い辺に対する直径の割合。1 で壁いっぱい。")]
    [SerializeField, Range(0.3f, 1.1f)] float circleFill = 0.92f;

    [Header("吸える判定")]
    [Tooltip("ドレインホールの口がこの距離（m）まで魔法陣に掛かれば吸える。大きいほど甘い。")]
    [SerializeField, Min(0f)] float catchMargin = 0.35f;

    [Tooltip("魔法陣の半径に対して、口が掛かればよい割合。1 なら輪の縁に触れただけで吸える。")]
    [SerializeField, Range(0.1f, 1.2f)] float catchRadiusFraction = 0.7f;

    [Header("合図")]
    [Tooltip("プレイヤーがこの距離（m）以内にいる間、『吸える』の合図（画面中央の R・手元の枠）を出す。")]
    [SerializeField, Min(0f)] float signalRange = 9f;

    [Header("吸われる（バラバラになって口へ）")]
    [Tooltip("破片の大きさの目安（m）。小さいほど細かく割れる。")]
    [SerializeField, Range(0.2f, 1.2f)] float shardSize = 0.5f;

    [Tooltip("割れて弾ける時間（実時間・秒）。このあと口へ吸い込まれ始める。")]
    [SerializeField, Range(0f, 0.5f)] float shardBurstSeconds = 0.14f;

    [Tooltip("破片が口へ吸い込まれきるまでの時間（実時間・秒）。破片ごとに少しずつずらす。")]
    [SerializeField, Range(0.15f, 2f)] float shardSuckSeconds = 0.55f;

    [Tooltip("割れる音（ランダムで1つ）。")]
    [SerializeField] AudioClip[] shatterClips = Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 1f)] float shatterVolume = 0.85f;

    [Header("当たったとき")]
    [Tooltip("当たった音（ランダムで1つ）。ガラスに当たる音。")]
    [SerializeField] AudioClip[] reflectClips = Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 1f)] float reflectVolume = 0.75f;

    [Header("消え方（時間切れ・プレイヤーの壁）")]
    [SerializeField, Min(0.01f)] float appearSeconds = 0.3f;
    [SerializeField, Min(0.01f)] float dissolveSeconds = 0.6f;

    [Header("デバッグ")]
    [SerializeField] bool logEvents = true;

    /// <summary>この壁が吸われた。</summary>
    public event Action Opened;

    /// <summary>どれかの魔法壁が吸われた（統計・チュートリアル用）。</summary>
    public static event Action<MagicWall> AnyOpened;

    /// <summary>この壁が削り切られて割れた（吸われたのではない）。</summary>
    public event Action Broken;

    enum State { Appearing, Closed, Shattered, Dissolving, Gone }

    public bool IsSolid => _state == State.Closed || _state == State.Appearing;
    public Vector2 Size => size;
    public float Thickness => thickness;
    public bool IsPlayerWall => _isPlayerWall;
    public bool IsBroken => !IsSolid;
    public int Remaining => _hp;
    public int MaxDurability => durability;

    static readonly int TilingId = Shader.PropertyToID("_Tiling");
    static readonly int PullId = Shader.PropertyToID("_Pull");
    static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int LineColorId = Shader.PropertyToID("_LineColor");
    static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");

    static readonly List<MagicWall> s_walls = new List<MagicWall>();
    static readonly List<MagicWall> s_playerWalls = new List<MagicWall>();
    static PlayerDrainHoleSkill s_drainHole;
    static float s_nextDrainHoleLookup;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_walls.Clear();
        s_playerWalls.Clear();
        s_drainHole = null;
        s_nextDrainHoleLookup = 0f;
        AnyOpened = null;
    }

    State _state = State.Closed;
    float _stateStartedUnscaled;
    Transform _membrane;
    MeshRenderer _membraneRenderer;
    BoxCollider _collider;
    NavMeshObstacle _obstacle;
    /// <summary>表（+Z 側から見える）と裏（-Z 側から見える）の 2 枚。どちらも向きは固定。</summary>
    readonly MagicCircleController[] _circles = new MagicCircleController[2];
    MagicCircleStyle _circleInstance;
    MaterialPropertyBlock _block;
    bool _signalRetained;
    float _basePulse = 0.6f;
    float _hitFlash;
    float _shake;
    int _hp;
    bool _hpBarMade;
    Color _baseColor, _baseLineColor, _baseEdgeColor;
    bool _isPlayerWall;
    float _expireAtUnscaled = -1f;

    // ── 置く・消す ───────────────────────────────

    void Awake()
    {
        _hp = durability;
        CacheBaseColors();
        EnsureParts();
        ApplySolid(true);
    }

    void Start()
    {
        // 頭上の耐久バー（鉱石と同じ。1 升 = 1）。
        if (!_hpBarMade)
        {
            _hpBarMade = true;
            ElementalOreHpBar.Create(this, size.y + 0.35f);
        }
    }

    void CacheBaseColors()
    {
        _baseColor = new Color(0.25f, 0.22f, 0.9f, 1f);
        _baseLineColor = new Color(0.55f, 0.85f, 1.6f, 1f);
        _baseEdgeColor = new Color(0.7f, 1.1f, 2.2f, 1f);
        if (wallMaterial == null)
            return;
        if (wallMaterial.HasProperty(ColorId)) _baseColor = wallMaterial.GetColor(ColorId);
        if (wallMaterial.HasProperty(LineColorId)) _baseLineColor = wallMaterial.GetColor(LineColorId);
        if (wallMaterial.HasProperty(EdgeColorId)) _baseEdgeColor = wallMaterial.GetColor(EdgeColorId);
    }

    void OnEnable()
    {
        if (!s_walls.Contains(this))
            s_walls.Add(this);
    }

    void OnDisable()
    {
        s_walls.Remove(this);
        s_playerWalls.Remove(this);
        ReleaseSignal();
    }

    void OnDestroy()
    {
        s_walls.Remove(this);
        s_playerWalls.Remove(this);
        ReleaseSignal();
        if (_circleInstance != null)
            Destroy(_circleInstance);
    }

    /// <summary>
    /// プレイヤーが技で出した壁として組み直す。出た瞬間に外から広がって現れ、<paramref name="lifetimeSeconds"/> 後に消える。
    /// 同時に置ける数を超えたら、いちばん古い壁から消す。
    /// </summary>
    public void ConfigureAsPlayerWall(Vector2 wallSize, float lifetimeSeconds, int maxConcurrent)
    {
        size = wallSize;
        _isPlayerWall = true;
        EnsureParts();
        if (_circleInstance != null)
        {
            Destroy(_circleInstance);
            _circleInstance = null;
        }

        _state = State.Appearing;
        _stateStartedUnscaled = Time.unscaledTime;
        _expireAtUnscaled = lifetimeSeconds > 0f ? Time.unscaledTime + lifetimeSeconds : -1f;
        _hp = durability;
        ApplySolid(true);
        ApplyShader(0f, 1f);
        PushOutOverlappingEnemies();

        s_playerWalls.Remove(this);
        s_playerWalls.Add(this);
        int limit = Mathf.Max(1, maxConcurrent);
        for (int i = 0; s_playerWalls.Count > limit && i < s_playerWalls.Count; )
        {
            MagicWall oldest = s_playerWalls[0];
            s_playerWalls.RemoveAt(0);
            if (oldest != null && oldest != this)
                oldest.BeginDissolve();
        }
    }

    /// <summary>
    /// ダンジョンの通路・強制戦闘部屋の入口に置く壁として、大きさを合わせて組み直す（2026-10-14）。
    /// 時間では消えない。耐久は満タンから。
    /// </summary>
    public void ConfigureAsDungeonWall(Vector2 wallSize)
    {
        size = new Vector2(Mathf.Max(0.5f, wallSize.x), Mathf.Max(0.5f, wallSize.y));
        if (_circleInstance != null)
        {
            Destroy(_circleInstance);
            _circleInstance = null;
        }
        EnsureParts();
        _hp = durability;
        _state = State.Appearing;
        _stateStartedUnscaled = Time.unscaledTime;
        ApplySolid(true);
        ApplyShader(0f, 1f);
        PushOutOverlappingEnemies();
    }

    /// <summary>膜・当たり・経路の遮断を（無ければ）作る。エディタの組み立てからも呼ぶ。</summary>
    public void EnsureParts()
    {
        if (_membrane == null)
        {
            Transform found = transform.Find("Membrane");
            if (found == null)
            {
                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Membrane";
                Collider c = go.GetComponent<Collider>();
                if (c != null)
                {
                    if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
                }
                go.transform.SetParent(transform, false);
                found = go.transform;
            }
            _membrane = found;
        }

        _membrane.gameObject.SetActive(true);
        _membrane.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
        _membrane.localRotation = Quaternion.identity;
        // 見た目の膜は薄く。厚いと横から見たとき箱に見える。
        _membrane.localScale = new Vector3(size.x, size.y, Mathf.Min(0.06f, thickness));

        _membraneRenderer = _membrane.GetComponent<MeshRenderer>();
        if (_membraneRenderer != null)
        {
            if (wallMaterial != null)
                _membraneRenderer.sharedMaterial = wallMaterial;
            _membraneRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _membraneRenderer.receiveShadows = false;
            // 魔法陣（加算の板）を膜より後に描く。同じ面にあるので、順を決めないとちらつく。
            _membraneRenderer.sortingOrder = -10;
            if (wallMaterial != null && wallMaterial.HasProperty(PulseId))
                _basePulse = wallMaterial.GetFloat(PulseId);
        }

        if (_collider == null)
            _collider = GetComponent<BoxCollider>();
        if (_collider == null)
            _collider = gameObject.AddComponent<BoxCollider>();
        _collider.center = new Vector3(0f, size.y * 0.5f, 0f);
        _collider.size = new Vector3(size.x, size.y, Mathf.Max(thickness, collisionThickness));

        if (_obstacle == null)
            _obstacle = GetComponent<NavMeshObstacle>();
        if (_obstacle == null)
            _obstacle = gameObject.AddComponent<NavMeshObstacle>();
        _obstacle.shape = NavMeshObstacleShape.Box;
        _obstacle.center = _collider.center;
        _obstacle.size = _collider.size;
        _obstacle.carveOnlyStationary = false;

        ApplyShader(0f, 0f);
    }

    bool _blocksNavigation = true;

    /// <summary>
    /// 経路（NavMesh）に穴を開けるか。空中に浮かせた壁は OFF にする ―― 下を敵が歩いて通れるのに、
    /// 経路だけ塞がれていると、敵が見えない壁の前で立ち往生する（2026-10-15）。
    /// </summary>
    public void SetBlocksNavigation(bool blocks)
    {
        _blocksNavigation = blocks;
        ApplySolid(IsSolid);
    }

    void ApplySolid(bool solid)
    {
        if (_collider != null)
            _collider.enabled = solid;
        if (_obstacle != null)
        {
            _obstacle.enabled = solid && _blocksNavigation;
            _obstacle.carving = solid && _blocksNavigation;
        }
    }

    Vector3 CircleWorldCenter => transform.TransformPoint(new Vector3(0f, size.y * 0.5f, 0f));

    /// <summary>スペルイーターのオートエイムが狙う点（魔法陣の中心。2026-11-19）。</summary>
    public Vector3 AutoAimPoint => CircleWorldCenter;

    float CircleRadius => Mathf.Min(size.x, size.y) * 0.5f * circleFill;

    // ── 毎フレーム ───────────────────────────────

    void Update()
    {
        _hitFlash = Mathf.MoveTowards(_hitFlash, 0f, GameplayWorldPause.DeltaTime * 3f);
        _shake = Mathf.MoveTowards(_shake, 0f, GameplayWorldPause.DeltaTime * 6f);
        TickShake();

        switch (_state)
        {
            case State.Appearing:
            {
                float u = Mathf.Clamp01((Time.unscaledTime - _stateStartedUnscaled) / appearSeconds);
                ApplyShader(0f, 1f - u);
                ShowCircle();
                TickCatch();
                if (u >= 1f)
                    _state = State.Closed;
                break;
            }

            case State.Closed:
                ApplyShader(0f, 0f);
                TickSignal();
                ShowCircle();
                TickCatch();
                if (_expireAtUnscaled > 0f && Time.unscaledTime >= _expireAtUnscaled)
                    BeginDissolve();
                break;

            case State.Dissolving:
            {
                float u = Mathf.Clamp01((Time.unscaledTime - _stateStartedUnscaled) / dissolveSeconds);
                float eased = 1f - (1f - u) * (1f - u);
                ApplyShader(0f, eased);
                if (u >= 1f)
                    Finish();
                break;
            }
        }
    }

    /// <summary>
    /// 真ん中の魔法陣を出し続ける。<b>表と裏に 1 枚ずつ、向きは固定。</b>
    ///
    /// 魔法陣の板は撃つ向きの<b>後ろ側</b>（撃ち手の側）からしか見えない作りなので、1 枚だとどちらか片面からしか見えない。
    /// 以前はプレイヤーのいる側へ 1 枚を向け直していたが、横を通ると向きが反転して、
    /// 魔法陣がくるっと回って見えた（2026-10-14）。両面に置いて、どちらも動かさない。
    /// </summary>
    void ShowCircle()
    {
        if (circleStyle == null)
            return;

        if (_circleInstance == null)
        {
            _circleInstance = Instantiate(circleStyle);
            _circleInstance.name = circleStyle.name + " (壁)";
            _circleInstance.radius = CircleRadius;
            _circleInstance.forwardOffset = 0f;
            // 大きい魔法陣は光も広く。2 枚ぶん重なるので明るさは半分ずつ。
            _circleInstance.lightRange = Mathf.Max(circleStyle.lightRange, CircleRadius * 3f);
            _circleInstance.lightPeakIntensity = circleStyle.lightPeakIntensity * 0.5f;
        }

        for (int i = 0; i < _circles.Length; i++)
        {
            float side = i == 0 ? 1f : -1f;   // 0 = 表（+Z 側から見る）, 1 = 裏（-Z 側から見る）
            MagicCircleController circle = _circles[i];
            if (circle == null)
            {
                var host = new GameObject(i == 0 ? "CircleFront" : "CircleBack");
                host.transform.SetParent(transform, false);
                circle = host.AddComponent<MagicCircleController>();
                // 吸える印は照準を合わせるほど見えていてほしい。照準の近くで薄めない。
                circle.FadeNearCrosshair = false;
                _circles[i] = circle;
            }

            Vector3 outward = transform.forward * side;
            // 膜の少しだけ外側へ浮かせる。向きは「見る人から壁へ」（＝外向きの逆）。
            circle.SetFixedPose(CircleWorldCenter + outward * 0.05f, -outward);
            // 保ちは長めに取る。毎フレーム延ばしているが、フレームが 0.3 秒以上詰まると（読み込み・GC）
            // 魔法陣の側の時計が延長を追い越して、その 1 フレームだけ消える（点滅して見える）。
            circle.Show(_circleInstance, null, null, charging: false, minVisibleSeconds: 1f);
            circle.Sustain(1f);
        }
    }

    // ── 吸われる ─────────────────────────────────

    void TickCatch()
    {
        PlayerDrainHoleSkill hole = ResolveDrainHole();
        if (hole == null || !hole.IsNetActive)
            return;

        Vector3 local = Quaternion.Inverse(hole.CastRotation) * (CircleWorldCenter - hole.CurrentBoxCenter);
        Vector3 half = hole.CurrentBoxSize * 0.5f;
        float reach = CircleRadius * catchRadiusFraction + catchMargin;

        // 口は前へ進みながら膜を通り抜けるので、奥行きは厚めに見る（1 フレームで飛び越えさせない）。
        bool inside = Mathf.Abs(local.x) <= half.x + reach
            && Mathf.Abs(local.y) <= half.y + reach
            && Mathf.Abs(local.z) <= half.z + thickness * 0.5f + catchMargin + 0.4f;
        if (!inside)
            return;

        Absorb(hole);
    }

    void Absorb(PlayerDrainHoleSkill hole)
    {
        if (!IsSolid)
            return;

        // 吸える時間（判定ウィンドウ）は敵の攻撃を待つ短い窓なので、壁へ届く前に切れていることがある。
        // その場合は開き直してから成立させる（そうしないと演出・奪取の側が成立を受け取らない）。
        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
        }

        // 破片の行き先（口の位置）は成立の前に取っておく。成立すると口は畳み始める。
        Vector3 mouth = hole.CurrentBoxCenter;

        // dealer = この壁。奪取（PlayerSkillAbsorbSteal）は壁の EnemySkillRewardOnDeath から技を取る。
        PlayerAbsorbState.NotifyAbsorbSuccess(transform, null, this);
        Shatter(hole, mouth);
    }

    /// <summary>バラバラになって口へ吸い込まれる。当たりはその瞬間に消える。</summary>
    void Shatter(PlayerDrainHoleSkill hole, Vector3 mouth)
    {
        if (!IsSolid)
            return;

        _state = State.Shattered;
        ApplySolid(false);
        ReleaseSignal();
        s_playerWalls.Remove(this);

        Vector3 toward = transform.forward;
        Transform player = ResolvePlayer();
        if (player != null && Vector3.Dot(player.position - transform.position, toward) < 0f)
            toward = -toward;

        MagicWallShatter.Spawn(
            transform, size, wallMaterial, shardSize, toward,
            hole, mouth, shardBurstSeconds, shardSuckSeconds);

        if (_membrane != null)
            _membrane.gameObject.SetActive(false);
        for (int i = 0; i < _circles.Length; i++)
        {
            if (_circles[i] == null)
                continue;
            // 割れた瞬間に一度光らせてから消す（保ちが長いので、止めるには部品ごと外す）。
            _circles[i].Pulse(1f);
            Destroy(_circles[i], 0.12f);
            _circles[i] = null;
        }

        PlayOne(shatterClips, CircleWorldCenter, shatterVolume);

        if (logEvents)
            Debug.Log($"[MagicWall] 吸われてバラバラになった: {name}", this);

        Opened?.Invoke();
        AnyOpened?.Invoke(this);

        // 破片が吸い込まれきるまで残してから片付ける（破片は自分で消える）。
        Invoke(nameof(Finish), shardBurstSeconds + shardSuckSeconds + 0.6f);
    }

    /// <summary>時間切れ・置き直しで、中心から崩れて消える。</summary>
    public void BeginDissolve()
    {
        if (!IsSolid)
            return;

        _state = State.Dissolving;
        _stateStartedUnscaled = Time.unscaledTime;
        ApplySolid(false);
        ReleaseSignal();
        s_playerWalls.Remove(this);
        for (int i = 0; i < _circles.Length; i++)
        {
            if (_circles[i] == null)
                continue;
            _circles[i].EndCharge(fadeNow: true);
            Destroy(_circles[i], dissolveSeconds * 0.6f);
            _circles[i] = null;
        }
    }

    void Finish()
    {
        _state = State.Gone;
        if (_isPlayerWall)
        {
            Destroy(gameObject);
            return;
        }

        if (_membrane != null)
            _membrane.gameObject.SetActive(false);
    }

    // ── 跳ね返し ─────────────────────────────────

    /// <summary>
    /// 球（半径 <paramref name="radius"/>）が <paramref name="from"/> から <paramref name="step"/> だけ進む間に、
    /// どれかの魔法壁の面に当たるか。当たるなら最初の壁と、当たった点・面の向き（球が来た側）・進んだ割合を返す。
    ///
    /// 壁は薄い板なので、板の厚みに球の半径を足した帯へ入る瞬間を解く（コライダーへの問い合わせは使わない ――
    /// 弾ごとにレイヤーや Trigger の扱いがばらばらなので、壁の側で幾何を持つほうが確実）。
    /// </summary>
    public static bool TryFindHit(
        Vector3 from, Vector3 step, float radius,
        out MagicWall wall, out Vector3 point, out Vector3 normal, out float fraction)
    {
        wall = null;
        point = default;
        normal = default;
        fraction = 1f;

        if (step.sqrMagnitude < 1e-10f)
            return false;

        float best = float.MaxValue;
        for (int i = s_walls.Count - 1; i >= 0; i--)
        {
            MagicWall w = s_walls[i];
            if (w == null)
            {
                s_walls.RemoveAt(i);
                continue;
            }

            if (!w.IsSolid)
                continue;

            Transform t = w.transform;
            Vector3 lf = t.InverseTransformPoint(from);
            Vector3 ls = t.InverseTransformVector(step);
            float halfZ = w.thickness * 0.5f + radius;
            float side = lf.z >= 0f ? 1f : -1f;

            // 板へ向かって進んでいない弾は見ない（背中から抜ける・並走する）。
            if (ls.z * side >= 0f)
                continue;

            float u;
            if (Mathf.Abs(lf.z) <= halfZ)
                u = 0f;    // もう帯の中にいる（壁際で撃った・生まれた）。その場で跳ね返す。
            else
            {
                u = (side * halfZ - lf.z) / ls.z;
                if (u < 0f || u > 1f)
                    continue;
            }

            Vector3 lp = lf + ls * u;
            float edge = radius * 0.5f;
            if (Mathf.Abs(lp.x) > w.size.x * 0.5f + edge)
                continue;
            if (lp.y < -edge || lp.y > w.size.y + edge)
                continue;

            if (u >= best)
                continue;

            best = u;
            wall = w;
            fraction = u;
            normal = t.forward * side;
            point = t.TransformPoint(new Vector3(
                Mathf.Clamp(lp.x, -w.size.x * 0.5f, w.size.x * 0.5f),
                Mathf.Clamp(lp.y, 0f, w.size.y),
                side * w.thickness * 0.5f));
        }

        return wall != null;
    }

    // ── 当たる・削れる・割れる（2026-10-14）────────────────

    /// <summary>
    /// 1 発ぶん当てる（<see cref="IOreHittable"/>）。0 なら削れずに白い火花だけ。
    /// 削れるたびに当たった所で光り、少し揺れて、ガラスの音を出す。残りが減るほど赤くなる。
    /// </summary>
    public bool ApplyOreHit(int amount, Vector3 hitPoint, Transform attacker)
    {
        if (!IsSolid)
            return false;

        // 画面上部に、敵の体力と同じ札で耐久を出す（削る前に知らせる）。プレイヤーが叩いたときだけ。
        if (attacker != null && attacker.root.CompareTag("Player"))
            EnemyTargetScreenHealthBar.NotifyBreakableHit(this, GameStrings.Get("skill.魔法壁.name"));

        Vector3 normal = transform.forward;
        if (Vector3.Dot(hitPoint - transform.position, normal) < 0f)
            normal = -normal;
        MagicWallReflectGlint.Spawn(hitPoint, normal);

        if (amount <= 0)
        {
            _hitFlash = Mathf.Max(_hitFlash, 0.35f);
            _shake = Mathf.Max(_shake, 0.25f);
            PlayOne(reflectClips, hitPoint, reflectVolume * 0.6f);
            return true;
        }

        _hp = Mathf.Max(0, _hp - amount);
        _hitFlash = 1f;
        _shake = 1f;
        PlayOne(reflectClips, hitPoint, reflectVolume);
        for (int i = 0; i < _circles.Length; i++)
        {
            if (_circles[i] != null)
                _circles[i].Warn(0.8f);
        }

        if (logEvents)
            Debug.Log($"[MagicWall] 削れた: {name} -{amount} 残り {_hp}/{durability}", this);

        if (_hp <= 0)
            Break(attacker != null ? attacker.position : hitPoint - normal);
        return true;
    }

    /// <summary>削り切られて割れる。破片は吸い込まれずに飛び散って消える。技は付かない（吸ったときだけ付く）。</summary>
    void Break(Vector3 from)
    {
        if (!IsSolid)
            return;

        _state = State.Shattered;
        ApplySolid(false);
        ReleaseSignal();
        s_playerWalls.Remove(this);

        Vector3 away = transform.forward;
        if (Vector3.Dot(from - transform.position, away) > 0f)
            away = -away;

        MagicWallShatter.SpawnBreak(transform, size, wallMaterial, shardSize, away, dangerColor, dangerLineColor, dangerEdgeColor);

        if (_membrane != null)
            _membrane.gameObject.SetActive(false);
        for (int i = 0; i < _circles.Length; i++)
        {
            if (_circles[i] == null)
                continue;
            _circles[i].EndCharge(fadeNow: true);
            Destroy(_circles[i], 0.12f);
            _circles[i] = null;
        }

        PlayOne(shatterClips, CircleWorldCenter, shatterVolume);

        if (logEvents)
            Debug.Log($"[MagicWall] 削り切られて割れた: {name}", this);

        Broken?.Invoke();
        Invoke(nameof(Finish), 1.6f);
    }

    /// <summary>
    /// 出した場所に敵がいたら、壁の外（近い側）へ押し出す。壁の中に敵が残ると、そのまま歩いて抜けてしまう。
    /// </summary>
    void PushOutOverlappingEnemies()
    {
        Vector3 center = transform.TransformPoint(new Vector3(0f, size.y * 0.5f, 0f));
        float halfZ = Mathf.Max(thickness, collisionThickness) * 0.5f;
        Vector3 half = new Vector3(size.x * 0.5f + 0.2f, size.y * 0.5f, halfZ + 0.5f);
        Collider[] hits = Physics.OverlapBox(center, half, transform.rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        var moved = new HashSet<Transform>();
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i];
            if (c == null || c.transform.IsChildOf(transform))
                continue;
            Transform root = c.transform.root;
            if (!root.CompareTag("Enemy") || !moved.Add(root))
                continue;

            float lz = transform.InverseTransformPoint(root.position).z;
            float side = lz >= 0f ? 1f : -1f;
            Vector3 target = root.position + transform.forward * (side * (halfZ + 0.6f) - lz);
            NavMeshAgent agent = root.GetComponentInChildren<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.Warp(target);
            else
                root.position = target;
        }
    }

    /// <summary>当たった瞬間だけ膜を細かく揺らす。</summary>
    void TickShake()
    {
        if (_membrane == null)
            return;
        Vector3 basePos = new Vector3(0f, size.y * 0.5f, 0f);
        if (_shake <= 0f)
        {
            _membrane.localPosition = basePos;
            return;
        }
        float k = _shake * _shake * 0.05f;
        _membrane.localPosition = basePos + new Vector3(UnityEngine.Random.Range(-k, k), UnityEngine.Random.Range(-k, k) * 0.5f, 0f);
    }

    // ── 見た目 ───────────────────────────────────

    void ApplyShader(float pull01, float dissolve01)
    {
        if (_membraneRenderer == null)
            return;

        _block ??= new MaterialPropertyBlock();
        _membraneRenderer.GetPropertyBlock(_block);
        _block.SetVector(TilingId, new Vector4(size.x, size.y, 0f, 0f));
        _block.SetFloat(PullId, Mathf.Max(pull01, _hitFlash * 0.6f));
        _block.SetFloat(DissolveId, dissolve01);

        // 残りの割合で、水色から赤へ。残り 3/8 以下は真っ赤で、速く明滅する（もうすぐ割れる）。
        float ratio = durability > 0 ? (float)_hp / durability : 1f;
        float danger = Mathf.Clamp01(Mathf.InverseLerp(1f, 3f / 8f, ratio));
        bool critical = ratio <= 3f / 8f + 1e-4f;
        float blink = critical ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14f) : 0f;
        _block.SetColor(ColorId, Color.Lerp(_baseColor, dangerColor, danger));
        _block.SetColor(LineColorId, Color.Lerp(_baseLineColor, dangerLineColor, danger) * (1f + blink * 0.6f + _hitFlash * 0.8f));
        _block.SetColor(EdgeColorId, Color.Lerp(_baseEdgeColor, dangerEdgeColor, danger) * (1f + blink * 0.8f + _hitFlash));
        _block.SetFloat(PulseId, _basePulse + pull01 * 1.4f + _hitFlash * 1.2f + blink * 0.6f);
        _membraneRenderer.SetPropertyBlock(_block);
    }

    static void PlayOne(AudioClip[] clips, Vector3 at, float volume)
    {
        if (clips == null || clips.Length == 0)
            return;
        AudioClip clip = clips[UnityEngine.Random.Range(0, clips.Length)];
        if (clip != null)
            CombatOneShotAudio.PlayAtPoint(clip, at, volume, 0.95f, 1.05f);
    }

    // ── 合図 ─────────────────────────────────────

    void TickSignal()
    {
        Transform player = ResolvePlayer();
        PlayerDrainHoleSkill hole = s_drainHole;
        bool want = player != null
            && hole != null
            && hole.IsUsable
            && (player.position - CircleWorldCenter).sqrMagnitude <= signalRange * signalRange;

        if (want && !_signalRetained)
        {
            AbsorbableThreatSignal.Retain(this);
            _signalRetained = true;
        }
        else if (!want)
        {
            ReleaseSignal();
        }
    }

    void ReleaseSignal()
    {
        if (!_signalRetained)
            return;
        AbsorbableThreatSignal.Release(this);
        _signalRetained = false;
    }

    static PlayerDrainHoleSkill ResolveDrainHole()
    {
        if (s_drainHole != null && s_drainHole.isActiveAndEnabled)
            return s_drainHole;

        if (Time.unscaledTime < s_nextDrainHoleLookup)
            return null;

        s_nextDrainHoleLookup = Time.unscaledTime + 1f;
        s_drainHole = FindFirstObjectByType<PlayerDrainHoleSkill>();
        return s_drainHole;
    }

    static Transform ResolvePlayer()
    {
        PlayerDrainHoleSkill hole = ResolveDrainHole();
        return hole != null ? hole.transform : null;
    }

    void OnValidate()
    {
        size.x = Mathf.Max(0.5f, size.x);
        size.y = Mathf.Max(0.5f, size.y);
    }

    void OnDrawGizmos()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = IsSolid ? new Color(0.45f, 0.75f, 1f, 0.9f) : new Color(0.4f, 0.4f, 0.4f, 0.5f);
        Gizmos.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), new Vector3(size.x, size.y, thickness));
        Gizmos.matrix = Matrix4x4.identity;
        Gizmos.DrawWireSphere(CircleWorldCenter, CircleRadius * catchRadiusFraction);
    }
}
