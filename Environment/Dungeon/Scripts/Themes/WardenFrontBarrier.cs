using UnityEngine;

/// <summary>
/// 番人の前の障壁（2026-10-16）。正面から来た攻撃（剣・魔法とも）を弾く。
///
/// 答え（DOOM Eternal のマローダーと同じ考え）:
/// ・<b>背中と横は通る</b>。静かに回り込む・背後を取るのが本命
/// ・<b>斬りかかる瞬間は障壁が開く</b>（<see cref="BanjaCombatAI.IsAttackBusy"/> の間）。振りを誘って、振りに合わせて返す
/// ・<b>殴り続ければ割れる</b>。耐久 <see cref="shieldMaxHp"/>（弾いた攻撃の量だけ減る）。割れたら <see cref="brokenSeconds"/> 秒は無い
/// ・<b>ダウン中・怯み中は消える</b>
///
/// 2026-10-16 自分「いつ貼ってるのか見えない／ダウン中にもバリアがある／壊せないから理不尽」→
/// 普段から見える濃さにし、張り直すときは小さく光ってから広がる（音つき）。減るほど赤くなる。
///
/// 見た目: 体の前の殻に、魔法壁と同じ素材（六角の紋様・立ちのぼる流れ・光る縁、S_MagicWall）を使う
/// （2026-10-16 自分「シールドの見た目が簡素すぎるから、魔法壁と同じ感じの素材使って」）。
/// 割れる・ダウンで消える・張り直すは、魔法壁と同じ「崩れ」（_Dissolve）で見せる。斬りかかる瞬間は半分崩れて穴が開く。
/// 魔法陣の形にはしない（魔法陣＝吸える、の約束と混ざるため）。
/// </summary>
[DisallowMultipleComponent]
public sealed class WardenFrontBarrier : MonoBehaviour, IDamageIntakeGuard
{
    [SerializeField, Range(20f, 90f)] float frontHalfAngle = 65f;

    [Header("耐久")]
    [Tooltip("弾いた攻撃の量だけ減り、0 で割れる。剣（10〜14）なら 4 発、溜めない火球（60）なら 1 発。")]
    [SerializeField, Min(1f)] float shieldMaxHp = 45f;
    [Tooltip("割れてから張り直すまでの秒。")]
    [SerializeField, Min(0f)] float brokenSeconds = 7f;
    [Tooltip("張り直しにかかる秒（この間は弾かない。光って広がるのが見える）。")]
    [SerializeField, Min(0.05f)] float reformSeconds = 0.8f;

    [Header("見た目（魔法壁の素材。Resources/WardenBarrier/M_WardenBarrier）")]
    [Tooltip("張っている間の膜の濃さ（_Alpha）。")]
    [SerializeField, Range(0f, 1f)] float idleAlpha = 0.32f;
    [SerializeField, Range(0f, 1f)] float flashAlpha = 0.35f;
    [Tooltip("弱ったときの色（魔法壁の dangerColor と同じ）。")]
    [SerializeField, ColorUsage(false, true)] Color dangerColor = new Color(0.85f, 0.1f, 0.12f, 1f);
    [SerializeField, ColorUsage(false, true)] Color dangerLineColor = new Color(2.4f, 0.45f, 0.35f, 1f);
    [SerializeField, ColorUsage(false, true)] Color dangerEdgeColor = new Color(3.2f, 0.6f, 0.4f, 1f);
    [Tooltip("斬りかかる瞬間（障壁が開く）の崩れ具合。穴が開いて見える。")]
    [SerializeField, Range(0f, 1f)] float openDissolve = 0.55f;

    [Header("音（Resources/WardenBarrier から読む）")]
    [SerializeField, Range(0f, 1f)] float hitVolume = 0.55f;
    [SerializeField, Range(0f, 1f)] float breakVolume = 0.9f;
    [SerializeField, Range(0f, 1f)] float reformVolume = 0.5f;

    enum State { Up, Broken, Reforming }

    BanjaCombatAI _ai;
    Health _health;
    EnemyCombatVitality _vitality;
    EnemyDownStateController _down;
    Transform _shell;
    Material _mat;
    float _flash;
    float _open;
    float _dissolve = 1f;
    float _burst;
    bool _wallShader;
    Color _baseColor, _baseLine, _baseEdge;
    static readonly int IdColor = Shader.PropertyToID("_Color");
    static readonly int IdLine = Shader.PropertyToID("_LineColor");
    static readonly int IdEdge = Shader.PropertyToID("_EdgeColor");
    static readonly int IdAlpha = Shader.PropertyToID("_Alpha");
    static readonly int IdPull = Shader.PropertyToID("_Pull");
    static readonly int IdPulse = Shader.PropertyToID("_Pulse");
    static readonly int IdDissolve = Shader.PropertyToID("_Dissolve");
    static readonly int IdTiling = Shader.PropertyToID("_Tiling");
    float _hp;
    float _brokenUntil;
    float _reformT = 1f;
    State _state = State.Up;

    static AudioClip[] s_hitClips;
    static AudioClip s_breakClip;
    static AudioClip s_reformClip;

    /// <summary>今、正面の攻撃を弾ける状態か（張っていて、ダウン・怯み・斬りかかり中でない）。</summary>
    public bool IsBlocking => _state == State.Up && !Suppressed && !Dormant && !IsOpen && !(_health != null && _health.IsDead);

    /// <summary>
    /// 眠っている（2026-10-19）。番人が気づいていない間は障壁を張らない（巡回中に盾を構えたまま歩かない）。
    /// 気づいた瞬間に false にすると、張り直しと同じ見せ方（小さく光って広がる・音）で盾が立つ。
    /// </summary>
    public bool Dormant
    {
        get => _dormant;
        set
        {
            if (_dormant == value) return;
            _dormant = value;
            if (!value && _state == State.Up)
            {
                _state = State.Reforming;
                _reformT = 0f;
                if (s_reformClip != null)
                    CombatOneShotAudio.PlayAtPoint(s_reformClip, transform.position + Vector3.up, reformVolume, 0.7f, 0.75f);
            }
        }
    }
    bool _dormant;

    void Start()
    {
        _ai = GetComponent<BanjaCombatAI>();
        _health = GetComponent<Health>();
        _vitality = GetComponent<EnemyCombatVitality>();
        _down = GetComponent<EnemyDownStateController>();
        _hp = shieldMaxHp;
        LoadClips();
        BuildShell();
        if (_health != null)
            _health.ReresolveDamageGuards();
    }

    void OnDestroy()
    {
        if (_mat != null)
            Destroy(_mat);
    }

    // 斬りかかる瞬間と、斬り終わりの隙（その場に立ち止まる）は開いている（2026-10-19 体幹とあわせて）
    bool IsOpen => ExternallyOpen || (_ai != null && (_ai.IsAttackBusy || _ai.IsInRecoverWindow));

    /// <summary>外から開けておく（掴みの間など。掴みの予兆は斬りどき）。</summary>
    public bool ExternallyOpen { get; set; }

    /// <summary>外から見た目を崩しておく（掴んで持ち上げている間など、画面を塞がないように）。</summary>
    public bool ExternallyHidden { get; set; }

    bool Suppressed => (_vitality != null && _vitality.IsStunned)
                       || (_down != null && (_down.IsDowned || _down.BlocksLocomotion()));

    public bool ShouldBlockDamage(float amount, in DamageHitContext context)
    {
        if (!isActiveAndEnabled || context.IsDamageOverTime || !IsBlocking)
            return false;

        Vector3 from;
        if (context.DamageSource != null)
            from = context.DamageSource.position;
        else if (context.WorldHitPoint.HasValue)
            from = context.WorldHitPoint.Value;
        else
            return false;

        Vector3 d = from - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude < 0.0001f)
            return false;
        return Vector3.Angle(transform.forward, d) <= frontHalfAngle;
    }

    public void OnDamageBlocked(float amount, in DamageHitContext context)
    {
        if (_state != State.Up)
            return;
        _flash = 1f;
        _hp -= Mathf.Max(1f, amount);
        Vector3 at = _shell != null ? _shell.position : transform.position + Vector3.up;
        if (_hp <= 0f)
        {
            Break(at);
            return;
        }
        if (s_hitClips != null && s_hitClips.Length > 0)
            CombatOneShotAudio.PlayAtPoint(s_hitClips[Random.Range(0, s_hitClips.Length)], at, hitVolume, 0.95f + 0.25f * (1f - _hp / shieldMaxHp), 1.05f + 0.25f * (1f - _hp / shieldMaxHp));
    }

    void Break(Vector3 at)
    {
        _state = State.Broken;
        _hp = 0f;
        _brokenUntil = Time.time + brokenSeconds;
        _burst = 1f;
        if (s_breakClip != null)
            CombatOneShotAudio.PlayAtPoint(s_breakClip, at, breakVolume, 0.9f, 1.0f);
    }

    void Update()
    {
        switch (_state)
        {
            case State.Broken:
                // ダウン・怯みの間は張り直さない（起き上がってから張る＝起きた瞬間が見える）
                if (Time.time >= _brokenUntil && !Suppressed && !(_health != null && _health.IsDead))
                {
                    _state = State.Reforming;
                    _reformT = 0f;
                    _hp = shieldMaxHp;
                    if (s_reformClip != null)
                        CombatOneShotAudio.PlayAtPoint(s_reformClip, transform.position + Vector3.up, reformVolume, 0.7f, 0.75f);
                }
                break;
            case State.Reforming:
                _reformT += Time.deltaTime / reformSeconds;
                if (_reformT >= 1f)
                {
                    _reformT = 1f;
                    _state = State.Up;
                    _flash = 0.8f;
                }
                break;
        }
    }

    void LateUpdate()
    {
        if (_mat == null)
            return;
        float dt = Time.deltaTime;
        _flash = Mathf.MoveTowards(_flash, 0f, dt * 3.5f);
        _burst = Mathf.MoveTowards(_burst, 0f, dt * 2.8f);
        _open = Mathf.MoveTowards(_open, IsOpen ? 1f : 0f, dt * 8f);
        bool dead = _health != null && _health.IsDead;

        // 崩れ: 張っている 0 ／ 斬りかかり中は半分 ／ 割れた・ダウン・死 1 ／ 張り直しは 1→0
        if (_state == State.Reforming && !Suppressed && !dead && !_dormant)
        {
            float k = 1f - (1f - _reformT) * (1f - _reformT);
            _dissolve = 1f - k;
        }
        else
        {
            float target = dead || Suppressed || _dormant || ExternallyHidden || _state != State.Up ? 1f : openDissolve * _open;
            _dissolve = Mathf.MoveTowards(_dissolve, target, dt * (target > _dissolve ? 3f : 6f));
        }

        float weak = _state == State.Up ? 1f - Mathf.Clamp01(_hp / shieldMaxHp) : 0f;
        // 弱っているときは速く明滅（あと少しで割れる）
        float blink = _state == State.Up && weak > 0.6f && !Suppressed ? 0.5f + 0.5f * Mathf.Sin(Time.time * 18f) : 0f;

        if (_wallShader)
        {
            float w = Mathf.Clamp01(weak * 1.25f);
            _mat.SetColor(IdColor, Color.Lerp(_baseColor, dangerColor, w));
            _mat.SetColor(IdLine, Color.Lerp(_baseLine, dangerLineColor, w));
            _mat.SetColor(IdEdge, Color.Lerp(_baseEdge, dangerEdgeColor, w) * (1f + 0.6f * blink + 1.2f * _flash));
            _mat.SetFloat(IdAlpha, Mathf.Clamp01(idleAlpha + _flash * flashAlpha + 0.15f * blink));
            _mat.SetFloat(IdPull, Mathf.Clamp01(_flash * 0.9f));                 // 当たると紋様が中へ引き込まれる
            _mat.SetFloat(IdPulse, 0.6f + _flash * 1.4f);                        // 波紋が強く出る
            _mat.SetFloat(IdDissolve, dead ? 1f : _dissolve);
        }
        else
        {
            Color c = Color.Lerp(new Color(0.55f, 0.85f, 1f, 1f), dangerColor, weak);
            c.a = dead ? 0f : (1f - _dissolve) * (idleAlpha * 0.75f + _flash * 0.75f) + _burst * 0.9f;
            _mat.SetColor("_BaseColor", c);
        }

        if (_shell != null)
        {
            float s;
            if (_burst > 0.001f)
                s = 1f + (1f - _burst) * 0.18f;                                  // 割れる: 少し膨らみながら崩れる
            else if (_state == State.Reforming)
                s = Mathf.Lerp(0.85f, 1f, 1f - (1f - _reformT) * (1f - _reformT));
            else
                s = 1f + _flash * 0.05f;
            _shell.localScale = Vector3.one * s;
        }
    }

    static void LoadClips()
    {
        if (s_hitClips != null)
            return;
        s_hitClips = Resources.LoadAll<AudioClip>("WardenBarrier/Hit");
        s_breakClip = Resources.Load<AudioClip>("WardenBarrier/Break");
        s_reformClip = Resources.Load<AudioClip>("WardenBarrier/Reform");
    }

    void BuildShell()
    {
        var go = new GameObject("FrontBarrier");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 1.0f, 0.15f);
        _shell = go.transform;

        // 体の前の球の一部（左右 ±70°、上下 ±50°）
        const int cols = 18, rows = 10;
        const float r = 0.95f;
        var verts = new Vector3[(cols + 1) * (rows + 1)];
        var uvs = new Vector2[verts.Length];
        var tris = new int[cols * rows * 6];
        for (int y = 0; y <= rows; y++)
        {
            float v = y / (float)rows;
            float pitch = Mathf.Lerp(-50f, 50f, v) * Mathf.Deg2Rad;
            for (int x = 0; x <= cols; x++)
            {
                float u = x / (float)cols;
                float yaw = Mathf.Lerp(-70f, 70f, u) * Mathf.Deg2Rad;
                int i = y * (cols + 1) + x;
                verts[i] = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch) * 1.15f, Mathf.Cos(yaw) * Mathf.Cos(pitch)) * r;
                uvs[i] = new Vector2(u, v);
            }
        }
        int t = 0;
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                int i = y * (cols + 1) + x;
                tris[t++] = i; tris[t++] = i + cols + 1; tris[t++] = i + 1;
                tris[t++] = i + 1; tris[t++] = i + cols + 1; tris[t++] = i + cols + 2;
            }
        }
        var mesh = new Mesh { name = "WardenBarrierShell", vertices = verts, uv = uvs, triangles = tris };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        // 魔法壁と同じ素材（Resources に写しを置き、ビルドでもシェーダーが入るようにしてある）
        Material wall = Resources.Load<Material>("WardenBarrier/M_WardenBarrier");
        if (wall != null)
        {
            _mat = new Material(wall);
            _wallShader = true;
            _baseColor = _mat.GetColor(IdColor);
            _baseLine = _mat.GetColor(IdLine);
            _baseEdge = _mat.GetColor(IdEdge);
            // 紋様の密度＝殻の広さ（m）。横は弧の長さ、縦は高さ。縁は殻の外周に出る
            _mat.SetVector(IdTiling, new Vector4(2.3f, 1.9f, 0f, 0f));
            _mat.SetFloat(IdDissolve, 1f);
        }
        else
        {
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            _mat = new Material(s);
            _mat.SetFloat("_Surface", 1f);
            _mat.SetFloat("_Blend", 2f); // 加算
            _mat.SetOverrideTag("RenderType", "Transparent");
            _mat.renderQueue = 3000;
            _mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _mat.SetInt("_ZWrite", 0);
            _mat.SetFloat("_Cull", 0f);
            _mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _mat.EnableKeyword("_BLENDMODE_ADD");
        }
        mr.sharedMaterial = _mat;
    }
}
