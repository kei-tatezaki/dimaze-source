using UnityEngine;

/// <summary>
/// 剣筋 1 本（2026-10-11）。<see cref="WeaponSlashArcDriver"/> が出す。
/// <para>
/// 形: キャラ基準の円弧の面に、三日月の帯（真ん中が太く、振り終わり側を少し太く）。帯は円すい状に傾けて厚みを持たせる
/// （平らな帯は面を真横から見ると線になる）。
/// 見た目: 下地（暗い層、半透明）と本体（足し算）の 2 枚。本体は先端と外側の縁がいちばん明るく、内側はノイズで散る。火花を先端から散らす。
/// 動き: 先頭が振り始めから振り終わりへ走る → 尾から消えながら、内側から削れ、外へ少し広がって消える。
/// 振っている間はキャラについていき、描き終えたらその場に残る。時間はゲームの時間（ヒットストップで止まる）。
/// </para>
/// </summary>
[DefaultExecutionOrder(220)]
public sealed class SlashArcEffect : MonoBehaviour
{
    const int Segments = 64;
    const int Rows = 4;   // 太さの方向の分割（円すいの傾きと内側のかすれ用）

    Mesh _mesh;
    MeshRenderer _renderer;
    MaterialPropertyBlock _mpb;
    Transform _owner;
    Vector3 _localPos;
    Quaternion _localRot;
    float _age = -1f, _draw, _fade;
    float _radius, _span0, _span1;
    float _prevHead;
    ParticleSystem _sparks;
    int _sparkBudget;
    SlashArcProfile _p;
    Color _sparkColor;
    float _spanDeg, _over;
    Vector4 _hc;
    bool _driven;         // 先頭を刀身の位置（Drive）で動かしている間
    float _drivenHead;    // メッシュの uv.x で
    float _releaseAge = -1f, _releaseHead;

    static readonly int HeadId = Shader.PropertyToID("_Head");
    static readonly int TailId = Shader.PropertyToID("_Tail");
    static readonly int FadeId = Shader.PropertyToID("_Fade");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int ExpandId = Shader.PropertyToID("_Expand");
    static readonly int CoreId = Shader.PropertyToID("_CoreColor");
    static readonly int EdgeId = Shader.PropertyToID("_EdgeColor");
    static readonly int BodyId = Shader.PropertyToID("_BodyColor");
    static readonly int UnderId = Shader.PropertyToID("_UnderColor");

    public bool IsPlaying => _age >= 0f;

    // ── 外から読む（属性の剣筋 ElementSlashFx が、弧に沿って炎・稲妻などを出すのに使う） ──
    float _lastHead;
    /// <summary>いま描けている先頭（メッシュの uv.x、0〜1）。</summary>
    public float Head => _lastHead;
    /// <summary>振り終わって消えはじめたか。</summary>
    public bool IsReleased => _releaseAge >= 0f || (!_driven && _age > _draw);
    public float Radius => _radius;

    float _innerRatio = 0.4f;
    /// <summary>つか側（刀身の根元）の半径を、切っ先の半径に対する割合で（0〜1）。属性の演出を刀身全体に出すのに使う。</summary>
    public float InnerRatio => _innerRatio;

    /// <summary>弧の上の点（ワールド）。<paramref name="t"/> はメッシュの uv.x（0〜1）、<paramref name="radiusMul"/> は半径の倍率（1 = 切っ先の外縁）。</summary>
    public Vector3 ArcWorldPoint(float t, float radiusMul = 1f)
    {
        float deg = Mathf.Lerp(_span0, _span1, Mathf.Clamp01(t));
        float a = deg * Mathf.Deg2Rad;
        float sArc = Mathf.Clamp01(deg / Mathf.Max(1f, _spanDeg));
        float hgt = ((_hc.x * sArc + _hc.y) * sArc + _hc.z) * sArc + _hc.w;
        return transform.TransformPoint(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (_radius * radiusMul) + Vector3.up * hgt);
    }

    /// <summary>弧の外向き（ワールド）。</summary>
    public Vector3 ArcWorldOutward(float t)
    {
        float a = Mathf.Lerp(_span0, _span1, Mathf.Clamp01(t)) * Mathf.Deg2Rad;
        return transform.TransformDirection(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
    }

    /// <summary>振る向き（ワールド）。</summary>
    public Vector3 ArcWorldTangent(float t)
    {
        float a = Mathf.Lerp(_span0, _span1, Mathf.Clamp01(t)) * Mathf.Deg2Rad;
        return transform.TransformDirection(new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)));
    }

    public static SlashArcEffect Create(string name)
    {
        var go = new GameObject(name);
        go.hideFlags = HideFlags.DontSave;
        var fx = go.AddComponent<SlashArcEffect>();
        fx.Init();
        return fx;
    }

    void Init()
    {
        var mf = gameObject.AddComponent<MeshFilter>();
        _renderer = gameObject.AddComponent<MeshRenderer>();
        _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
        _renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        _renderer.allowOcclusionWhenDynamic = false;
        _renderer.enabled = false;
        _mesh = new Mesh { name = "SlashArc" };
        mf.sharedMesh = _mesh;
        _mpb = new MaterialPropertyBlock();
    }

    /// <summary>剣筋を出す。<paramref name="owner"/> はキャラ（位置と左右の向きが基準）。</summary>
    public void Play(Transform owner, SlashArcProfile p, SlashArcProfile.Stroke s, Color tint, ParticleSystem sparks, Color? bodyTint = null)
    {
        if (owner == null || p == null || s == null || p.arcMaterial == null)
            return;
        _owner = owner;
        _p = p;
        _sparks = sparks;
        _localPos = s.center;
        _localRot = Quaternion.Euler(s.euler);
        _draw = Mathf.Clamp(s.drawSeconds, p.minDrawSeconds, p.maxDrawSeconds);
        _fade = Mathf.Max(0.02f, p.fadeSeconds);
        _radius = Mathf.Max(0.2f, s.radius * p.radiusScale);
        _innerRatio = Mathf.Clamp(s.innerRadius * p.radiusScale / _radius, 0.05f, 0.9f);
        float width = Mathf.Clamp((s.radius - s.innerRadius) * p.radiusScale * p.widthScale, p.minWidth, p.maxWidth);
        float over = s.spanDeg * p.spanOvershoot;
        _span0 = -over;
        _span1 = s.spanDeg + over;
        _spanDeg = Mathf.Max(1f, s.spanDeg);
        _over = over;
        _hc = s.heightCoeffs;
        _driven = s.baked && s.progress != null && s.progress.length > 1;
        _drivenHead = ArcToMesh(0f);
        _releaseAge = -1f;

        // 円すいの傾きの向き: キャラの後ろ上（カメラが居やすい側）。キャラ基準で決めるので、見る角度では変わらない
        Vector3 towardCam = Quaternion.Inverse(_localRot) * new Vector3(0f, 0.7071f, -0.7071f);
        float coneSign = towardCam.y >= 0f ? 1f : -1f;
        BuildMesh(width, p.coneTilt * coneSign);

        if (p.underlayMaterial != null)
            _renderer.sharedMaterials = new[] { p.underlayMaterial, p.arcMaterial };
        else
            _renderer.sharedMaterials = new[] { p.arcMaterial };

        tint.a = 1f;
        Color core = Color.Lerp(Color.white, tint, 0.12f) * p.coreIntensity;
        Color edge = tint * p.edgeIntensity;
        // bodyTint: 帯の奥（縁と違う色）を外から決める（属性の剣筋で、縁と奥を別の色にして単色に見せない）
        Color body = (bodyTint.HasValue ? new Color(bodyTint.Value.r, bodyTint.Value.g, bodyTint.Value.b, 1f) : Color.Lerp(tint, p.bodyShift, p.bodyShiftMix)) * p.bodyIntensity;
        _mpb.Clear();
        _mpb.SetColor(CoreId, core);
        _mpb.SetColor(EdgeId, edge);
        _mpb.SetColor(BodyId, body);
        _mpb.SetColor(UnderId, p.underlayColor);
        _mpb.SetFloat(SeedId, Random.Range(0f, 64f));
        _mpb.SetFloat(ExpandId, p.expand * _radius);
        _sparkColor = Color.Lerp(Color.white, tint, 0.35f) * p.sparkIntensity;
        _sparkBudget = p.sparkCount;
        _prevHead = 0f;
        _lastHead = 0f;
        _age = 0f;
        Place();
        Apply();
        _renderer.enabled = true;
    }

    /// <summary>弧の進み s（0〜1、刀身の位置）をメッシュの uv.x へ（前後の伸ばし分を足す）。</summary>
    float ArcToMesh(float s) => Mathf.Clamp01((s * _spanDeg + _over) / (_spanDeg + 2f * _over));

    /// <summary>先頭を刀身の今の位置に合わせる（ドライバーが毎フレーム呼ぶ）。</summary>
    public void Drive(float arcProgress)
    {
        if (!_driven || _age < 0f) return;
        _drivenHead = Mathf.Max(_drivenHead, ArcToMesh(Mathf.Clamp01(arcProgress)));
    }

    /// <summary>振りが終わった: ここから先頭を端まで走らせて、消していく。</summary>
    public void Release()
    {
        if (_age < 0f || _releaseAge >= 0f) return;
        _releaseAge = _age;
        _releaseHead = _driven ? _drivenHead : EaseOutCubic(_age / _draw);
    }

    public void Stop()
    {
        _age = -1f;
        _owner = null;
        if (_renderer != null)
            _renderer.enabled = false;
    }

    void Place()
    {
        if (_owner == null)
            return;
        Vector3 fwd = _owner.forward;
        fwd.y = 0f;
        Quaternion yaw = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
        transform.SetPositionAndRotation(_owner.position + yaw * _localPos, yaw * _localRot);
    }

    void LateUpdate()
    {
        if (_age < 0f)
            return;
        _age += Time.deltaTime;
        if (_driven && _releaseAge < 0f && _age > _draw * 3f + 0.2f)
            Release();        // ドライバーから来なくなった（安全装置）
        // 消え終わるまでキャラについていく（踏み込み・歩きで置いていかれない）。
        // 前は描き終えたらその場に残していたが、振り終わりの後も踏み込み（居合い・2 撃目）や歩きで体が進むので、
        // 剣筋が刀から離れて取り残されて見えた（2026-10-11 自分「エフェクトが刀に追従してない」）
        Place();
        float endAge = _driven ? (_releaseAge >= 0f ? _releaseAge + 0.04f + _fade : float.MaxValue) : _draw + _fade;
        if (_age >= endAge)
        {
            Stop();
            return;
        }
        Apply();
    }

    static float EaseOutCubic(float x) { x = 1f - Mathf.Clamp01(x); return 1f - x * x * x; }

    void Apply()
    {
        float head, tail, fade;
        if (_driven)
        {
            if (_releaseAge < 0f)
            {
                head = _drivenHead;
                tail = 0f;
                fade = 0f;
            }
            else
            {
                float ra = _age - _releaseAge;
                head = Mathf.Lerp(_releaseHead, 1f, EaseOutCubic(ra / 0.04f));
                float tt = Mathf.Clamp01(ra / (0.04f + _fade));
                tail = tt * tt * 1.1f;
                fade = Mathf.Clamp01((ra - 0.04f) / _fade);
            }
        }
        else
        {
            head = EaseOutCubic(_age / _draw);
            float tt = Mathf.Clamp01((_age - _draw * 0.4f) / (_draw * 0.6f + _fade));
            tail = tt * tt * 1.1f;
            fade = Mathf.Clamp01((_age - _draw) / _fade);
        }
        _mpb.SetFloat(HeadId, head);
        _mpb.SetFloat(TailId, tail);
        _mpb.SetFloat(FadeId, fade);
        _renderer.SetPropertyBlock(_mpb);
        EmitSparks(head);
        _prevHead = head;
        _lastHead = head;
    }

    /// <summary>先端から火花を散らす（振る向きと逆へ少し、外へ少し。置いていかれるように）。</summary>
    void EmitSparks(float head)
    {
        if (_sparks == null || _sparkBudget <= 0 || (!_driven && _age > _draw * 1.1f) || (_driven && _releaseAge >= 0f && _age - _releaseAge > 0.05f))
            return;
        float dh = head - _prevHead;
        if (dh <= 0f)
            return;
        int n = Mathf.Min(_sparkBudget, Mathf.Max(1, Mathf.RoundToInt(_p.sparkCount * dh * 1.15f)));
        _sparkBudget -= n;
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < n; i++)
        {
            float t = Mathf.Lerp(_prevHead, head, Random.value);
            float a = Mathf.Lerp(_span0, _span1, t) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 tan = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
            float r = _radius * Random.Range(0.82f, 1.03f);
            Vector3 pos = transform.TransformPoint(dir * r);
            Vector3 vel = transform.TransformDirection(
                -tan * Random.Range(0.2f, 0.7f) + dir * Random.Range(0.4f, 1f) + Random.insideUnitSphere * 0.35f) * _p.sparkSpeed;
            ep.position = pos;
            ep.velocity = vel;
            ep.startLifetime = _p.sparkLifetime * Random.Range(0.5f, 1.2f);
            ep.startSize = _p.sparkSize * Random.Range(0.6f, 1.3f);
            ep.startColor = _sparkColor;
            _sparks.Emit(ep, 1);
        }
    }

    void BuildMesh(float width, float coneTilt)
    {
        int cols = Segments + 1;
        var verts = new Vector3[cols * Rows];
        var uvs = new Vector2[verts.Length];
        var tris = new int[Segments * (Rows - 1) * 6];
        for (int i = 0; i < cols; i++)
        {
            float t = i / (float)Segments;
            float a = Mathf.Lerp(_span0, _span1, t) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            // 三日月: 両端は細く、振り終わり側を少し太く（勢いが乗った側）
            // sin(π) は float だとわずかに負になり、0.6 乗が NaN になった（メッシュの境界が壊れる）→ 0 未満を切る
            float w = width * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * Mathf.Clamp01(t))), 0.6f) * Mathf.Lerp(0.65f, 1.2f, t);
            // 面からの高さ（弧の進み s の 3 次式。伸ばした所は端の値）
            float sArc = Mathf.Clamp01((Mathf.Lerp(_span0, _span1, t)) / _spanDeg);
            float hgt = ((_hc.x * sArc + _hc.y) * sArc + _hc.z) * sArc + _hc.w;
            for (int j = 0; j < Rows; j++)
            {
                float v = j / (float)(Rows - 1);         // 0 = 内側、1 = 外側の縁
                float inward = (1f - v) * w;
                // 内側ほど面から離す（円すい）。外側の縁は円弧の上
                verts[i * Rows + j] = dir * (_radius - inward) + Vector3.up * (coneTilt * inward + hgt);
                uvs[i * Rows + j] = new Vector2(t, v);
            }
        }
        int k = 0;
        for (int i = 0; i < Segments; i++)
            for (int j = 0; j < Rows - 1; j++)
            {
                int a0 = i * Rows + j, a1 = a0 + 1, b0 = a0 + Rows, b1 = b0 + 1;
                tris[k++] = a0; tris[k++] = b0; tris[k++] = a1;
                tris[k++] = a1; tris[k++] = b0; tris[k++] = b1;
            }
        _mesh.Clear();
        _mesh.vertices = verts;
        _mesh.uv = uvs;
        _mesh.triangles = tris;
        _mesh.RecalculateBounds();
        // 外へ広がる分だけ境界を広げる（カメラから外れて消えないように）
        Bounds b = _mesh.bounds;
        b.Expand(_radius * 0.5f);
        _mesh.bounds = b;
    }

    void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }
}
