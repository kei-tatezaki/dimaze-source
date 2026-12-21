using System.Collections.Generic;
using UnityEngine;

/// <summary>AirSlash 1 種類ぶんの見た目設定。物理と魔力で別々に持つ。</summary>
[System.Serializable]
public struct MajakAirSlashLook
{
    [Tooltip("斬撃本体 (DIMAZE/FX/MajakAirSlash)。物理は屈折、魔力は加算。")]
    public Material slashMaterial;
    [Tooltip("尾を引く粒 (DIMAZE/FX/MajakSoftParticle)。")]
    public Material trailMaterial;
    [Tooltip("足元の砂煙 (DIMAZE/FX/MajakSoftParticle アルファ)。空なら出さない。")]
    public Material dustMaterial;

    [Header("形")]
    [Tooltip("三日月の半径（m）。")]
    [Min(0.5f)] public float radius;
    [Tooltip("弧の下端（度）。負で下へ。地面をかすめる角度にする。")]
    public float arcFromDegrees;
    [Tooltip("弧の上端（度）。")]
    public float arcToDegrees;
    [Tooltip("刃先から尾までの奥行き（m）。")]
    [Min(0.05f)] public float depth;
    [Tooltip("断面の横幅の半分（m）。0 だと真横からしか見えない板になる。")]
    [Min(0f)] public float wedgeHalfWidth;
    [Tooltip("ON: 三日月の中心（刃先の一番前）を地面の高さに置く。上下対称の弧なら下半分が地面に埋まり、\n"
        + "地面を裂きながら進む絵になる。OFF: 弾の高さに置く。")]
    public bool buryHalf;

    [Header("尾")]
    [ColorUsage(true, true)] public Color trailColor;
    [Min(0f)] public float trailRate;
    [Min(0.01f)] public float trailSize;
    [Tooltip("ON: 尾を細い線（伸びた粒）で描く。風の筋に向く。")]
    public bool trailStretched;

    [Header("砂煙")]
    public Color dustColor;
    [Min(0f)] public float dustRate;

    [Header("地割れ（刃の両脇の地面が盛り上がる）")]
    [Tooltip("ON: 刃が通った跡の両脇から岩が突き上がり、しばらく残ってから沈む。buryHalf と一緒に使う。")]
    public bool groundRupture;
    [Tooltip("何 m 進むごとに岩を出すか。")]
    [Min(0.2f)] public float ruptureSpacing;
    [Tooltip("刃の線から岩までの横の距離（m）。")]
    [Min(0f)] public float ruptureLateral;
    [Tooltip("岩の高さ（m）。")]
    [Min(0.1f)] public float ruptureHeight;
    [Tooltip("床のマテリアルが拾えなかったときの岩のマテリアル。")]
    public Material ruptureFallbackMaterial;

    [Header("光")]
    [ColorUsage(false, false)] public Color lightColor;
    [Min(0f)] public float lightIntensity;
    [Min(0.5f)] public float lightRange;

    [Header("着弾")]
    [ColorUsage(true, true)] public Color impactColor;
    [Min(0)] public int impactCount;
}

/// <summary>
/// AirSlash の見た目。弾（<see cref="EnemyRangedProjectile"/>）の子に置く。
/// 三日月のメッシュを実行時に作り、出現・消滅をシェーダーの値で動かす。
///
/// 三日月は「上下 + 前後」の面に立てる（縦斬りの軌跡そのもの）。
/// 板だと正面から線にしか見えないので、断面を楔（くさび）にして幅を持たせる。
/// </summary>
[DisallowMultipleComponent]
public sealed class MajakAirSlashVisual : MonoBehaviour
{
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");

    const float UnfoldSeconds = 0.09f;
    const float FadeSeconds = 0.28f;

    MajakAirSlashLook _look;
    float _lifetime;
    float _age;
    float _baseIntensity = 1f;
    MeshRenderer _renderer;
    MaterialPropertyBlock _mpb;
    Light _light;

    public MeshRenderer SlashRenderer => _renderer;

    /// <param name="groundLocalY">このオブジェクトから見た地面の高さ（砂煙の位置）。</param>
    public void Init(MajakAirSlashLook look, float lifetime, float groundLocalY)
    {
        _look = look;
        _lifetime = Mathf.Max(0.2f, lifetime);
        _mpb = new MaterialPropertyBlock();

        var mf = gameObject.AddComponent<MeshFilter>();
        mf.sharedMesh = BuildCrescent(look);
        _renderer = gameObject.AddComponent<MeshRenderer>();
        _renderer.sharedMaterial = look.slashMaterial;
        _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
        _renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

        if (look.slashMaterial != null && look.slashMaterial.HasProperty(IntensityId))
            _baseIntensity = look.slashMaterial.GetFloat(IntensityId);

        if (look.lightIntensity > 0.01f)
        {
            var lg = new GameObject("Light");
            lg.transform.SetParent(transform, false);
            lg.transform.localPosition = look.buryHalf
                ? new Vector3(0f, look.radius * 0.3f, -look.depth * 0.3f)
                : new Vector3(0f, 0.6f, -0.3f);
            _light = lg.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = look.lightColor;
            _light.range = look.lightRange;
            _light.intensity = 0f;
            _light.shadows = LightShadows.None;
        }

        // 尾は弾の子にしない。弾が消えた瞬間に尾まで消えると、軌跡が途切れて見える。
        var trailGo = new GameObject("MajakAirSlashTrail");
        trailGo.transform.SetPositionAndRotation(transform.position, transform.rotation);
        var trail = trailGo.AddComponent<MajakAirSlashTrail>();
        if (look.buryHalf)
            transform.localPosition = new Vector3(0f, groundLocalY, 0f);
        float bottomRad = look.arcFromDegrees * Mathf.Deg2Rad;
        Vector3 groundPoint = look.buryHalf
            ? new Vector3(0f, 0.05f, 0f)
            : new(0f, groundLocalY + 0.05f, look.radius * Mathf.Cos(bottomRad) - look.radius);
        trail.Init(transform, _renderer, look, groundPoint);

        if (look.groundRupture)
        {
            var ruptureGo = new GameObject("MajakGroundRupture");
            ruptureGo.AddComponent<MajakGroundRupture>().Init(transform, look);
        }

        var impact = gameObject.AddComponent<MajakAirSlashImpact>();
        impact.Init(look);

        transform.localScale = new Vector3(1f, 0.3f, 0.3f);
        Apply(0f);
    }

    void Update()
    {
        if (_renderer == null)
            return;
        if (_absorbing)
        {
            UpdateAbsorb();
            return;
        }
        _age += Time.deltaTime;
        Apply(_age);
    }

    // ───────────────────────── 吸収 ─────────────────────────
    //
    // 渦に飲まれたときの見せ方。他の弾は 0.16 秒で一気に潰れるが、この斬撃は大きいので
    // 一瞬で消すと『消えた』にしか見えない。
    //   1) 掴む   : その場で止まって震え、強く光る（渦が捕まえた）
    //   2) 吸い込む: 渦の口へ巻き込まれながら、縮み・ほどけ・光の粒になって流れ込む
    // どちらも実時間で進める。吸収の瞬間はヒットストップと吸収スローが掛かるので、
    // スケール時間だと止まったまま動かなくなる。

    const float AbsorbGrabSeconds = 0.24f;
    const float AbsorbDrainSeconds = 0.9f;
    const float AbsorbSwirlDegrees = 320f;

    bool _absorbing;
    float _absorbAge;
    bool _drainStarted;
    Vector3 _absorbStartPos;
    Quaternion _absorbStartRot;
    Vector3 _absorbStartScale;
    Vector3 _drainOffset;
    PlayerDrainHoleSkill _vortex;
    Transform _absorbPlayer;
    ParticleSystem _drainStream;
    Vector3[] _meshVerts;

    public bool IsAbsorbing => _absorbing;

    /// <summary>
    /// 渦に飲まれた。弾から切り離された状態で呼ぶこと（弾はこの直後に消える）。
    /// </summary>
    /// <summary>
    /// ドレインホールに吸われたとき、ほかの魔法（火球など）と同じく、今の形のまま細かい粒に変わって
    /// 渦の奥へ吸い込まれる（2026-11-02 本人「ちゃんと他の魔法と同じで粒子になって吸収される様に」）。
    /// 粒にできたら true（このオブジェクトは消える）。できなければ false ―― 呼び手は前の <see cref="BeginAbsorb"/> に戻す。
    /// </summary>
    public bool TryShatterIntoVortex()
    {
        if (_absorbing || !AbsorbDissolveFx.ShatterOnAbsorb)
            return false;
        if (PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole)
            return false;
        PlayerDrainHoleSkill vortex = FindFirstObjectByType<PlayerDrainHoleSkill>();
        if (vortex == null || !vortex.AbsorbDissolveOn)
            return false;
        Vector3[] pts = AbsorbShapeSampler.FromRenderers(gameObject, AbsorbDissolveFx.ShatterPointCount);
        if (pts == null || pts.Length == 0)
            return false;
        // 刃の色（HDR）を明るさだけそろえて渡す。そのままだと白く飛ぶ。
        Color c = _look.trailColor;
        float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (m > 1e-4f) c = new Color(c.r / m, c.g / m, c.b / m, 1f);
        vortex.PlayAbsorbDissolveFromPoints(pts, c, AbsorbDissolveFx.ShatterHoldSeconds, AbsorbDissolveFx.ShatterStaggerSeconds);
        Destroy(gameObject);
        return true;
    }

    public void BeginAbsorb()
    {
        if (_absorbing || _renderer == null)
            return;

        _absorbing = true;
        _absorbAge = 0f;
        _drainStarted = false;
        _absorbStartPos = transform.position;
        _absorbStartRot = transform.rotation;
        // 出現直後（刃が開き切る前）に飲まれても、掴んだ瞬間は開き切った大きさで見せる。
        // 開きかけの薄い刃のまま止めると、何が掴まれたのか分からない。
        _absorbStartScale = Vector3.one;

        if (PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole)
            _vortex = FindFirstObjectByType<PlayerDrainHoleSkill>();
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        _absorbPlayer = p != null ? p.transform : null;

        MeshFilter mf = GetComponent<MeshFilter>();
        _meshVerts = mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertices : null;

        if (_look.trailMaterial != null)
        {
            var streamRoot = new GameObject("MajakAirSlashDrainStream");
            _drainStream = MajakFx.CreateParticles("Stream", streamRoot.transform, _look.trailMaterial, stretch: true);
            var main = _drainStream.main;
            main.useUnscaledTime = true;
            main.loop = false;
            main.duration = 3f;
            main.maxParticles = 1500;
            main.startSpeed = 0f;
            var em = _drainStream.emission;
            em.rateOverTime = 0f;
            var shape = _drainStream.shape;
            shape.enabled = false;
            MajakFx.FadeOverLifetime(_drainStream, _look.trailColor);
            var sol = _drainStream.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
            _drainStream.GetComponent<ParticleSystemRenderer>().velocityScale = 0.05f;
            _drainStream.Play();
        }
    }

    Vector3 AbsorbMouth()
    {
        if (_vortex != null)
            return _vortex.CurrentBoxCenter;
        if (_absorbPlayer != null)
            return _absorbPlayer.position + Vector3.up * 1.2f;
        return _absorbStartPos;
    }

    Vector3 AbsorbAxis()
    {
        Vector3 axis = _vortex != null ? _vortex.CastRotation * Vector3.forward : _absorbStartRot * Vector3.forward;
        return axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.forward;
    }

    void UpdateAbsorb()
    {
        // 1 フレームで大きく飛ばない（読み込みの引っかかりで吸収が一瞬で終わらないように）
        _absorbAge += Mathf.Min(GameplayWorldPause.DeltaTime, 0.05f);
        float intensity;
        float dissolve;
        float lightScale;

        if (_absorbAge < AbsorbGrabSeconds)
        {
            // 1) 掴む: その場で止まる。震えは最初が強く、だんだん締まっていく
            float g = _absorbAge / AbsorbGrabSeconds;
            float shake = Mathf.Lerp(0.22f, 0.05f, g);
            transform.position = _absorbStartPos + Random.insideUnitSphere * shake;
            transform.rotation = _absorbStartRot;
            transform.localScale = _absorbStartScale * Mathf.Lerp(1f, 1.07f, Mathf.Sin(g * Mathf.PI * 0.5f));
            intensity = _baseIntensity * Mathf.Lerp(2.8f, 1.7f, g) * (1f + 0.25f * Mathf.Sin(_absorbAge * 90f));
            dissolve = 0f;
            lightScale = Mathf.Lerp(2.2f, 1.4f, g);
        }
        else
        {
            Vector3 mouth = AbsorbMouth();
            if (!_drainStarted)
            {
                _drainStarted = true;
                _drainOffset = _absorbStartPos - mouth;
            }

            // 2) 吸い込む: 刃は<b>その場から動かさない</b>。9m ある刃ごと口へ飛ばすと、
            //    飲まれるというより『刃が突っ込んでくる』に見える。刃はその場で縮み・ほどけ、
            //    剥がれた光の粒だけが口へ流れ込む ―― 吸われているのは魔力、という絵になる。
            float u = Mathf.Clamp01((_absorbAge - AbsorbGrabSeconds) / AbsorbDrainSeconds);
            transform.position = _absorbStartPos;
            transform.rotation = _absorbStartRot;
            // 大きさは最初から一定の速さで縮める（位置と同じ加速にすると前半止まって見える）
            transform.localScale = _absorbStartScale * 1.07f * Mathf.Lerp(1f, 0.03f, u);
            intensity = _baseIntensity * Mathf.Lerp(1.7f, 3.2f, u);
            dissolve = Mathf.Lerp(0f, 0.9f, Mathf.SmoothStep(0.3f, 1f, u));
            lightScale = Mathf.Lerp(1.4f, 2.4f, u);

            EmitDrainStream(mouth, Mathf.RoundToInt(Mathf.Lerp(45f, 12f, u)));

            if (u >= 1f)
            {
                FinishAbsorb();
                return;
            }
        }

        _renderer.GetPropertyBlock(_mpb);
        _mpb.SetFloat(DissolveId, dissolve);
        _mpb.SetFloat(AlphaId, 1f);
        _mpb.SetFloat(IntensityId, intensity);
        _renderer.SetPropertyBlock(_mpb);

        if (_light != null)
            _light.intensity = Mathf.Max(_look.lightIntensity, 4f) * lightScale;
    }

    /// <summary>刃の表面から光の粒を剥がして、渦の口へ流し込む。</summary>
    void EmitDrainStream(Vector3 mouth, int count)
    {
        if (_drainStream == null || _meshVerts == null || _meshVerts.Length == 0)
            return;

        var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
        for (int i = 0; i < count; i++)
        {
            Vector3 pos = transform.TransformPoint(_meshVerts[Random.Range(0, _meshVerts.Length)]);
            if (pos.y < _absorbStartPos.y - 0.2f)
                continue; // 地面に埋まっている側からは出さない
            float life = Random.Range(0.25f, 0.5f);
            ep.position = pos;
            ep.velocity = (mouth - pos) / life;
            ep.startLifetime = life;
            ep.startSize = _look.trailSize * Random.Range(0.6f, 1.3f);
            ep.startColor = _look.trailColor;
            _drainStream.Emit(ep, 1);
        }
    }

    void FinishAbsorb()
    {
        if (_drainStream != null)
        {
            _drainStream.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Destroy(_drainStream.transform.parent != null ? _drainStream.transform.parent.gameObject : _drainStream.gameObject, 1.2f);
            _drainStream = null;
        }
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (_drainStream != null)
            Destroy(_drainStream.transform.parent != null ? _drainStream.transform.parent.gameObject : _drainStream.gameObject, 1.2f);
    }

    void Apply(float age)
    {
        float unfold = Mathf.Clamp01(age / UnfoldSeconds);
        unfold = 1f - (1f - unfold) * (1f - unfold) * (1f - unfold);
        float yz = Mathf.Lerp(0.3f, 1f, unfold);
        transform.localScale = new Vector3(1f, yz, yz);

        float fade = Mathf.Clamp01((age - (_lifetime - FadeSeconds)) / FadeSeconds);
        float flash = age < 0.06f ? 1.9f : 1f;
        float flicker = 1f + 0.1f * Mathf.Sin(age * 71f) + 0.06f * Mathf.Sin(age * 133f);

        _renderer.GetPropertyBlock(_mpb);
        _mpb.SetFloat(DissolveId, fade * 1.05f);
        _mpb.SetFloat(AlphaId, 1f);
        _mpb.SetFloat(IntensityId, _baseIntensity * flash * flicker);
        _renderer.SetPropertyBlock(_mpb);

        if (_light != null)
            _light.intensity = _look.lightIntensity * (1f - fade) * flicker * Mathf.Lerp(1.6f, 1f, unfold);
    }

    /// <summary>
    /// 三日月の楔を作る。刃先 (uv.y=1) は x=0 の1本の線、尾 (uv.y=0) は左右 ±w に開く。
    /// 2枚の面が刃先で合わさるので、どの角度から見ても幅がある。
    /// </summary>
    public static Mesh BuildCrescent(MajakAirSlashLook look)
    {
        const int Segments = 40;
        float r = Mathf.Max(0.5f, look.radius);
        float d = Mathf.Clamp(look.depth, 0.05f, r * 0.9f);
        var center = new Vector3(0f, 0f, -r);

        int vertsPerSheet = (Segments + 1) * 2;
        var verts = new Vector3[vertsPerSheet * 2];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new int[Segments * 6 * 2];

        int ti = 0;
        for (int sheet = 0; sheet < 2; sheet++)
        {
            float side = sheet == 0 ? 1f : -1f;
            int vb = sheet * vertsPerSheet;
            for (int i = 0; i <= Segments; i++)
            {
                float u = i / (float)Segments;
                float a = Mathf.Lerp(look.arcFromDegrees, look.arcToDegrees, u) * Mathf.Deg2Rad;
                var dir = new Vector3(0f, Mathf.Sin(a), Mathf.Cos(a));
                float w = look.wedgeHalfWidth * Mathf.Sin(u * Mathf.PI);

                Vector3 lead = center + dir * r;
                Vector3 back = center + dir * (r - d);
                back.x = side * w;

                verts[vb + i * 2] = lead;
                verts[vb + i * 2 + 1] = back;
                uvs[vb + i * 2] = new Vector2(u, 1f);
                uvs[vb + i * 2 + 1] = new Vector2(u, 0f);
                colors[vb + i * 2] = Color.white;
                colors[vb + i * 2 + 1] = Color.white;

                if (i == Segments)
                    continue;

                int a0 = vb + i * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                tris[ti++] = a0; tris[ti++] = a1; tris[ti++] = b0;
                tris[ti++] = b0; tris[ti++] = a1; tris[ti++] = b1;
            }
        }

        var mesh = new Mesh { name = "MajakAirSlashCrescent" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}

/// <summary>
/// 斬撃の尾（粒）と足元の砂煙。弾を追いかけるだけの別オブジェクト。
/// 弾が消えたら放出を止め、残った粒が消えるのを待ってから自分も消える。
/// </summary>
public sealed class MajakAirSlashTrail : MonoBehaviour
{
    Transform _target;
    ParticleSystem _trail;
    ParticleSystem _dust;
    bool _stopped;
    bool _dustStopped;
    MajakAirSlashVisual _targetVisual;

    public void Init(Transform target, MeshRenderer shapeSource, MajakAirSlashLook look, Vector3 groundLocalPoint)
    {
        _target = target;

        if (look.trailMaterial != null && look.trailRate > 0.01f)
        {
            _trail = MajakFx.CreateParticles("Trail", transform, look.trailMaterial, look.trailStretched);
            var main = _trail.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(look.trailSize * 0.5f, look.trailSize);
            main.startColor = look.trailColor;
            main.maxParticles = 600;
            var em = _trail.emission;
            em.rateOverTime = look.trailRate;
            var shape = _trail.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.MeshRenderer;
            shape.meshRenderer = shapeSource;
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
            MajakFx.FadeOverLifetime(_trail, look.trailColor);
            var sol = _trail.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
            if (look.trailStretched)
            {
                var r = _trail.GetComponent<ParticleSystemRenderer>();
                r.velocityScale = 0f;
                r.lengthScale = 6f;
                var vel = _trail.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.Local;
                vel.z = new ParticleSystem.MinMaxCurve(-3f, -1f);
                vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
                vel.y = new ParticleSystem.MinMaxCurve(0f, 0f);
            }
            _trail.Play();
        }

        if (look.dustMaterial != null && look.dustRate > 0.01f)
        {
            _dust = MajakFx.CreateParticles("Dust", transform, look.dustMaterial, stretch: false);
            _dust.transform.localPosition = groundLocalPoint;
            var main = _dust.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.9f);
            main.startColor = look.dustColor;
            main.gravityModifier = 0.25f;
            main.maxParticles = 300;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var em = _dust.emission;
            em.rateOverTime = look.dustRate;
            var shape = _dust.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 55f;
            shape.radius = 0.25f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            MajakFx.FadeOverLifetime(_dust, look.dustColor);
            var sol = _dust.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.6f));
            _dust.Play();
        }
    }

    void LateUpdate()
    {
        if (_target == null || !_target.gameObject.activeInHierarchy)
        {
            if (!_stopped)
            {
                _stopped = true;
                if (_trail != null) _trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                if (_dust != null) _dust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                Destroy(gameObject, 1.2f);
            }
            return;
        }

        if (!_dustStopped && _dust != null)
        {
            if (_targetVisual == null)
                _targetVisual = _target.GetComponent<MajakAirSlashVisual>();
            if (_targetVisual != null && _targetVisual.IsAbsorbing)
            {
                _dustStopped = true;
                _dust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        transform.SetPositionAndRotation(_target.position, _target.rotation);
    }
}

/// <summary>斬撃が壁や相手に当たって消えるときの破片。</summary>
public sealed class MajakAirSlashImpact : ProjectileImpactVfx
{
    MajakAirSlashLook _look;

    public void Init(MajakAirSlashLook look) => _look = look;

    public override void PlayImpact(Vector3 point, Vector3 incomingDirection)
    {
        Material mat = _look.trailMaterial != null ? _look.trailMaterial : _look.dustMaterial;
        if (mat == null || _look.impactCount <= 0)
            return;

        var go = new GameObject("MajakAirSlashImpact");
        go.transform.SetPositionAndRotation(point,
            incomingDirection.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(-incomingDirection) : Quaternion.identity);

        var shards = MajakFx.CreateParticles("Shards", go.transform, mat, stretch: true);
        var main = shards.main;
        main.loop = false;
        main.duration = 0.3f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
        main.startColor = _look.impactColor;
        main.gravityModifier = 0.6f;
        var em = shards.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)_look.impactCount) });
        var shape = shards.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.3f;
        MajakFx.FadeOverLifetime(shards, _look.impactColor);
        shards.GetComponent<ParticleSystemRenderer>().velocityScale = 0.04f;
        shards.Play();

        var flash = MajakFx.CreateParticles("Flash", go.transform, mat, stretch: false);
        var fm = flash.main;
        fm.loop = false;
        fm.duration = 0.15f;
        fm.startLifetime = 0.14f;
        fm.startSpeed = 0f;
        fm.startSize = 3.2f;
        fm.startColor = _look.impactColor;
        var fe = flash.emission;
        fe.rateOverTime = 0f;
        fe.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)1) });
        var fshape = flash.shape;
        fshape.enabled = false;
        var fsize = flash.sizeOverLifetime;
        fsize.enabled = true;
        fsize.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.4f, 1f, 1.3f));
        MajakFx.FadeOverLifetime(flash, _look.impactColor);
        flash.Play();

        if (_look.lightIntensity > 0.01f)
        {
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = _look.lightColor;
            light.range = _look.lightRange * 1.3f;
            light.intensity = _look.lightIntensity * 2f;
            light.shadows = LightShadows.None;
            go.AddComponent<MajakFxLightFade>().Begin(light, 0.25f);
        }

        Destroy(go, 1.2f);
    }
}

/// <summary>ライトを短く消していくだけの部品。</summary>
public sealed class MajakFxLightFade : MonoBehaviour
{
    Light _light;
    float _start;
    float _seconds;
    float _from;

    public void Begin(Light light, float seconds)
    {
        _light = light;
        _seconds = Mathf.Max(0.02f, seconds);
        _from = light.intensity;
        _start = Time.time;
    }

    void Update()
    {
        if (_light == null)
            return;
        float t = Mathf.Clamp01((Time.time - _start) / _seconds);
        _light.intensity = _from * (1f - t) * (1f - t);
    }
}

/// <summary>マジャークの AirSlash まわりで使う、粒の組み立て。</summary>
public static class MajakFx
{
    public static ParticleSystem CreateParticles(string name, Transform parent, Material material, bool stretch)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        if (stretch)
        {
            r.velocityScale = 0.06f;
            r.lengthScale = 2f;
        }
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    public static void FadeOverLifetime(ParticleSystem ps, Color color)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.7f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);
    }
}


/// <summary>
/// 斬撃が地面を裂いていく跡。刃の根元（地面の線）を追いかけ、一定距離ごとに
/// 左右から岩を突き上げる。岩は<b>その場の床のマテリアル</b>を使うので、
/// 別の物が生えたのではなく『床そのものが割れて持ち上がった』に見える。
/// </summary>
public sealed class MajakGroundRupture : MonoBehaviour
{
    static Mesh[] s_shardMeshes;

    Transform _target;
    MajakAirSlashVisual _targetVisual;
    MajakAirSlashLook _look;
    Vector3 _lastSpawn;
    bool _hasLast;
    int _count;

    public void Init(Transform target, MajakAirSlashLook look)
    {
        _target = target;
        _look = look;
        EnsureMeshes();
    }

    void LateUpdate()
    {
        if (_target == null || !_target.gameObject.activeInHierarchy)
        {
            Destroy(gameObject);
            return;
        }

        // 渦に飲まれている間はもう裂かない（刃は地面を離れて口へ向かっている）
        if (_targetVisual == null)
            _targetVisual = _target.GetComponent<MajakAirSlashVisual>();
        if ((_targetVisual != null && _targetVisual.IsAbsorbing) || _target.lossyScale.y < 0.5f)
            return;

        Vector3 p = _target.position;
        Vector3 fwd = _target.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-6f) return;
        fwd.Normalize();

        if (!_hasLast)
        {
            _hasLast = true;
            _lastSpawn = p;
            SpawnPair(p, fwd);
            return;
        }

        float spacing = Mathf.Max(0.2f, _look.ruptureSpacing);
        Vector3 d = p - _lastSpawn; d.y = 0f;
        // 速いときに間が空かないよう、1 フレームで進んだぶんを刻んで埋める
        int guard = 0;
        while (d.magnitude >= spacing && guard++ < 40)
        {
            _lastSpawn += d.normalized * spacing;
            SpawnPair(_lastSpawn, fwd);
            d = p - _lastSpawn; d.y = 0f;
        }
    }

    /// <summary>
    /// 1 歩ぶんの地割れ。<b>隙間なく敷き詰める</b>のが肝 ―― 岩がポツポツ離れて出ると
    /// 『岩が生えた』に見え、地面が裂けて盛り上がった壁には見えない。
    /// 間隔は岩の幅より狭くして前後の岩を必ず重ね、横にも 3 列（内・主・外）を重ねて
    /// 刃の線から外側まで途切れない土手にする。
    /// </summary>
    void SpawnPair(Vector3 center, Vector3 fwd)
    {
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float h = _look.ruptureHeight;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 outward = right * side;
            float lateral = _look.ruptureLateral;
            // 内側（刃のすぐ脇）: 低めで裂け目の縁を作る
            SpawnShard(center + outward * (lateral * 0.45f) + fwd * Random.Range(-0.1f, 0.1f), outward, 0.6f);
            // 主列: 一番高い土手
            SpawnShard(center + outward * (lateral * Random.Range(0.95f, 1.05f)) + fwd * Random.Range(-0.1f, 0.1f), outward, 1f);
            // 外列: 崩れて広がる裾
            SpawnShard(center + outward * (lateral + h * 0.5f) + fwd * Random.Range(-0.15f, 0.15f), outward, 0.55f);
        }

        // 刃の真下は細かく砕けて跳ねる
        if (_count++ % 3 == 0)
            SpawnShard(center, Random.value < 0.5f ? right : -right, 0.3f);
    }

    void SpawnShard(Vector3 pos, Vector3 outward, float sizeScale)
    {
        if (!TryGround(pos, out Vector3 ground, out Material mat))
            return;

        var go = new GameObject("RuptureShard");
        go.transform.position = ground;
        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = s_shardMeshes[Random.Range(0, s_shardMeshes.Length)];
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        // 数が多いので影は主列だけ
        mr.shadowCastingMode = sizeScale >= 0.99f ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;

        float h = _look.ruptureHeight * sizeScale * Random.Range(0.85f, 1.15f);
        float w = Mathf.Max(h * Random.Range(0.75f, 0.95f), _look.ruptureSpacing * 2.2f);
        var shard = go.AddComponent<MajakRuptureShard>();
        shard.Begin(ground, outward, new Vector3(w, h, w * Random.Range(0.7f, 1.2f)));
    }

    bool TryGround(Vector3 pos, out Vector3 ground, out Material mat)
    {
        ground = pos;
        mat = _look.ruptureFallbackMaterial;
        if (Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 8f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            // 床以外（壁・敵・プレイヤー）に当たったら出さない
            if (hit.normal.y < 0.6f || hit.rigidbody != null || hit.collider.GetComponentInParent<Health>() != null)
                return false;
            ground = hit.point;
            Renderer rend = hit.collider.GetComponentOrNull<Renderer>() ?? hit.collider.GetComponentInParent<Renderer>();
            if (rend != null && rend.sharedMaterial != null && !(rend is SkinnedMeshRenderer))
                mat = rend.sharedMaterial;
        }
        return mat != null;
    }

    static void EnsureMeshes()
    {
        if (s_shardMeshes != null)
            return;
        s_shardMeshes = new Mesh[4];
        var rng = new System.Random(1234);
        for (int i = 0; i < s_shardMeshes.Length; i++)
            s_shardMeshes[i] = BuildShard(rng);
    }

    /// <summary>
    /// 尖った岩の塊。底面は地面の下まで伸ばしてあるので、沈むときに底が見えない。
    /// 面ごとに頂点を分けてフラットシェーディングにする（岩の割れ面に見える）。
    /// </summary>
    static Mesh BuildShard(System.Random rng)
    {
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        const int sides = 5;
        var ring = new Vector3[sides];
        var mid = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = (i / (float)sides + R(-0.06f, 0.06f)) * Mathf.PI * 2f;
            float rad = R(0.38f, 0.55f);
            ring[i] = new Vector3(Mathf.Cos(a) * rad, -0.35f, Mathf.Sin(a) * rad);
            mid[i] = new Vector3(Mathf.Cos(a) * rad * R(0.55f, 0.8f), R(0.35f, 0.6f), Mathf.Sin(a) * rad * R(0.55f, 0.8f));
        }
        Vector3 tip = new Vector3(R(-0.12f, 0.12f), 1f, R(-0.12f, 0.12f));

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            int s = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(new Vector2(a.x + a.y, a.z)); uvs.Add(new Vector2(b.x + b.y, b.z)); uvs.Add(new Vector2(c.x + c.y, c.z));
            tris.Add(s); tris.Add(s + 1); tris.Add(s + 2);
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Tri(ring[i], mid[i], ring[j]);
            Tri(ring[j], mid[i], mid[j]);
            Tri(mid[i], tip, mid[j]);
        }
        var mesh = new Mesh { name = "MajakRuptureShard" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}

/// <summary>
/// 盛り上がった岩 1 つ。地面の下から一気に突き上がり、少し残ってから沈んで消える。
/// </summary>
public sealed class MajakRuptureShard : MonoBehaviour
{
    const float RiseSeconds = 0.11f;
    const float HoldSeconds = 0.55f;
    const float SinkSeconds = 0.8f;

    Vector3 _ground;
    Vector3 _size;
    Quaternion _rot;
    float _age;
    float _overshoot;

    public void Begin(Vector3 ground, Vector3 outward, Vector3 size)
    {
        _ground = ground;
        _size = size;
        _overshoot = Random.Range(1.08f, 1.22f);
        // 刃から外へ倒れるように傾ける（裂け目から押し出された向き）
        Vector3 axis = Vector3.Cross(Vector3.up, outward.normalized);
        _rot = Quaternion.AngleAxis(Random.Range(18f, 38f), axis)
             * Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up);
        transform.rotation = _rot;
        Apply(0f);
    }

    void Update()
    {
        _age += Time.deltaTime;
        Apply(_age);
        if (_age > RiseSeconds + HoldSeconds + SinkSeconds)
            Destroy(gameObject);
    }

    void Apply(float age)
    {
        float up;
        if (age < RiseSeconds)
        {
            float u = age / RiseSeconds;
            up = 1f - (1f - u) * (1f - u) * (1f - u);
            up *= _overshoot;
        }
        else if (age < RiseSeconds + HoldSeconds)
        {
            float u = (age - RiseSeconds) / 0.12f;
            up = Mathf.Lerp(_overshoot, 1f, Mathf.Clamp01(u));
        }
        else
        {
            float u = Mathf.Clamp01((age - RiseSeconds - HoldSeconds) / SinkSeconds);
            up = 1f - u * u;
        }

        // 高さのぶん地面から出す（メッシュの原点は地面、上端が y=1）。沈むときは地面の下へ下がる
        float depth = (1f - up) * _size.y * 1.1f;
        transform.position = _ground - Vector3.up * depth;
        transform.localScale = new Vector3(_size.x, _size.y, _size.z);
        // 突き上がる瞬間は少し細く、落ち着くと太る
        float squash = age < RiseSeconds ? Mathf.Lerp(0.7f, 1f, age / RiseSeconds) : 1f;
        transform.localScale = new Vector3(_size.x * squash, _size.y, _size.z * squash);
    }
}
