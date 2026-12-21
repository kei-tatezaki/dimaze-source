using UnityEngine;

/// <summary>
/// 草ゴロツキの見た目（2026-11-16 夜の作業）。体を若葉色に染め、殻の背中に草の束が生える。
/// 遠目でもふつうのゴロツキ（白）・炎・氷と見分けがつくように。突進の属性が緑（RushElement.Wind）のゴロツキにだけ付く。
/// </summary>
[DisallowMultipleComponent]
public sealed class GorotsukiGrassLook : MonoBehaviour
{
    public static bool Enabled = true;
    static readonly Color Tint = new Color(0.62f, 1f, 0.5f, 1f);
    // 苔の膜があるときは殻の地の色を残す（全身を緑に塗ると苔のまだらが見えない）
    static readonly Color TintWithMoss = new Color(0.85f, 1f, 0.8f, 1f);

    GrassBladesFx[] _tufts;
    readonly System.Collections.Generic.List<Transform> _bones = new System.Collections.Generic.List<Transform>();
    readonly System.Collections.Generic.List<Vector3> _local = new System.Collections.Generic.List<Vector3>();
    EnemyHitFlash _flash;
    Health _health;

    // ── 苔と蔓の膜（2026-11-16 本人「草が上に生えただけで他とクオリティの差がすごくない？」→ 案 1）──
    /// <summary>OFF で前の見た目（色と背中の草だけ）。</summary>
    public static bool MossShell = true;
    SkinnedMeshRenderer _moss;
    Material _mossMat;
    float _mossIntensity = 1f, _mossTarget = 1f;
    GorotsukiShellPlates _plates;
    GorotsukiSlimeHop _hop;
    bool _wasGrounded = true;
    float _nextFootprint;
    ParticleSystem _spores, _burst;

    public static void Attach(Component owner)
    {
        if (!Enabled || owner == null) return;
        Health h = owner.GetComponentInParent<Health>();
        GameObject root = h != null ? h.gameObject : owner.gameObject;
        if (root.GetComponent<GorotsukiGrassLook>() == null)
            root.AddComponent<GorotsukiGrassLook>();
    }

    void Start()
    {
        EnemyTelegraphedSpinCharge rush = GetComponentInChildren<EnemyTelegraphedSpinCharge>(true);
        if (rush == null || !rush.IsWindRush || rush.RushElementKind != RushElement.Wind)
        {
            Destroy(this);
            return;
        }
        _health = GetComponent<Health>();
        _flash = GetComponentInChildren<EnemyHitFlash>(true);
        if (_flash != null) _flash.SetBaseTint(MossShell && Resources.Load<Material>("GorotsukiMoss/M_GorotsukiMoss") != null ? TintWithMoss : Tint);

        // 背中の草の束: 背骨の骨（body / body.002 / body.001）の真上の殻の表面に生やし、骨に付けて体と一緒に動かす
        SkinnedMeshRenderer body = null;
        foreach (var r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (r.sharedMesh != null && r.sharedMesh.isReadable && (body == null || r.sharedMesh.vertexCount > body.sharedMesh.vertexCount)) body = r;
        Vector3[] world = null;
        if (body != null)
        {
            var m = new Mesh();
            body.BakeMesh(m, true);
            Vector3[] vs = m.vertices;
            Destroy(m);
            Matrix4x4 w = body.transform.localToWorldMatrix;
            world = new Vector3[vs.Length];
            for (int i = 0; i < vs.Length; i++) world[i] = w.MultiplyPoint3x4(vs[i]);
        }
        string[] boneNames = { "body", "body.002", "body.001" };
        var list = new System.Collections.Generic.List<GrassBladesFx>();
        for (int i = 0; i < boneNames.Length; i++)
        {
            Transform bone = FindDeep(transform, boneNames[i]);
            if (bone == null) continue;
            Vector3 bp = bone.position;
            Vector3 top = bp + Vector3.up * 0.5f;
            if (world != null)
            {
                float best = float.MinValue;
                foreach (var v in world)
                {
                    float dx = v.x - bp.x, dz = v.z - bp.z;
                    if (dx * dx + dz * dz > 0.04f) continue;
                    if (v.y > best) { best = v.y; top = v; }
                }
            }
            var t = GrassBladesFx.Spawn(top - Vector3.up * 0.03f, 0.14f, 9, grow: false);
            t.SetHeight01(0.42f);
            list.Add(t);
            _bones.Add(bone);
            _local.Add(bone.InverseTransformPoint(top - Vector3.up * 0.03f));
        }
        _tufts = list.ToArray();

        if (MossShell)
            BuildMoss();
    }

    void BuildMoss()
    {
        _plates = GetComponent<GorotsukiShellPlates>();
        _hop = GetComponent<GorotsukiSlimeHop>();
        Material src = Resources.Load<Material>("GorotsukiMoss/M_GorotsukiMoss");
        if (_plates == null || src == null)
            return;
        _plates.EnsureBuilt();
        SkinnedMeshRenderer owner = null;
        foreach (var r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (_plates.Owns(r)) { owner = r; break; }
        Mesh mesh = _plates.ArmorShellMesh;
        if (owner == null || mesh == null || _plates.IsPeeled)
            return;

        var go = new GameObject("MossShell");
        go.transform.SetParent(owner.transform.parent, false);
        go.transform.localPosition = owner.transform.localPosition;
        go.transform.localRotation = owner.transform.localRotation;
        go.transform.localScale = owner.transform.localScale;
        _moss = go.AddComponent<SkinnedMeshRenderer>();
        _moss.sharedMesh = mesh;
        _moss.bones = owner.bones;
        _moss.rootBone = owner.rootBone;
        _moss.localBounds = owner.localBounds;
        _moss.updateWhenOffscreen = owner.updateWhenOffscreen;
        _mossMat = new Material(src) { name = "GorotsukiMoss (runtime)", hideFlags = HideFlags.DontSave };
        _moss.sharedMaterial = _mossMat;
        _moss.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _moss.receiveShadows = true;
        // 生まれたときに苔がふわっと広がる
        _mossIntensity = 0f;
        _mossTarget = 1f;
        _mossMat.SetFloat("_Intensity", 0f);

        _plates.ShellHit += OnShellHit;
        BuildParticles();
    }

    void BuildParticles()
    {
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null) return;
        // 体のまわりを漂う胞子と葉（炎の火の粉・水の雫に当たる）
        _spores = MakeSystem("MossSpores", cat.particleAdditive, false);
        if (_spores != null)
        {
            var main = _spores.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.25f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.7f, 1f, 0.35f, 0.9f), new Color(1f, 0.95f, 0.5f, 0.8f));
            main.gravityModifier = -0.02f;
            main.maxParticles = 40;
            var em = _spores.emission; em.rateOverTime = 5f;
            var sh = _spores.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.55f;
            var col = _spores.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var noise = _spores.noise; noise.enabled = true; noise.strength = 0.25f; noise.frequency = 0.6f;
            _spores.transform.localPosition = Vector3.up * 0.55f / Mathf.Max(0.01f, transform.lossyScale.y);
            _spores.Play();
        }
        // 殻が割れた時に舞う葉と花びら
        _burst = MakeSystem("MossBurst", LeafMaterial(cat), true);
        if (_burst != null)
        {
            var main = _burst.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.35f;
            main.maxParticles = 120;
            main.playOnAwake = false;
            var em = _burst.emission; em.rateOverTime = 0f;
            var sh = _burst.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.5f;
            var rot = _burst.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
            var noise = _burst.noise; noise.enabled = true; noise.strength = 0.6f; noise.frequency = 0.8f;
            var vel = _burst.limitVelocityOverLifetime; vel.enabled = true; vel.limit = 2.2f; vel.dampen = 0.15f;
            _burst.transform.localPosition = Vector3.up * 0.6f / Mathf.Max(0.01f, transform.lossyScale.y);
        }
    }

    static Material s_leafMat;
    static Texture2D s_leafTex;

    /// <summary>舞う葉・花びらの形（先のとがった葉の形を実行時に描く）。</summary>
    static Material LeafMaterial(ElementCatalog cat)
    {
        Material baseMat = cat.particleAlpha != null ? cat.particleAlpha : cat.particleAdditive;
        if (baseMat == null) return null;
        if (s_leafMat != null) return s_leafMat;
        const int N = 32;
        s_leafTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "MossLeaf", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float halfW = 0.55f * Mathf.Sqrt(Mathf.Max(0f, 1f - v * v)) * (1f - 0.35f * Mathf.Max(0f, v));   // 上がとがった葉
                float d = halfW - Mathf.Abs(u);
                float a = Mathf.Clamp01(d * N * 0.25f);
                float vein = Mathf.Abs(u) < 0.05f ? 0.8f : 1f;   // 真ん中の葉脈
                px[y * N + x] = new Color(vein, vein, vein, a);
            }
        s_leafTex.SetPixels(px);
        s_leafTex.Apply();
        s_leafMat = new Material(baseMat) { name = "MossLeaf (runtime)", hideFlags = HideFlags.DontSave };
        if (s_leafMat.HasProperty("_BaseMap")) s_leafMat.SetTexture("_BaseMap", s_leafTex);
        if (s_leafMat.HasProperty("_MainTex")) s_leafMat.SetTexture("_MainTex", s_leafTex);
        return s_leafMat;
    }

    ParticleSystem MakeSystem(string n, Material mat, bool world)
    {
        if (mat == null) return null;
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = world ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    void OnShellHit(bool broken)
    {
        if (!broken || _moss == null) return;
        // 苔が裂けて、葉と花びらがぶわっと舞う。蔓は切れて垂れ（草が一瞬はじけて沈む）
        _mossTarget = 0f;
        if (_burst != null)
        {
            var e = new ParticleSystem.EmitParams { applyShapeToPosition = true };
            e.startColor = new Color(0.32f, 0.62f, 0.16f, 1f); _burst.Emit(e, 30);
            e.startColor = new Color(0.62f, 0.86f, 0.3f, 1f); _burst.Emit(e, 18);
            e.startColor = new Color(1f, 0.97f, 0.92f, 1f); _burst.Emit(e, 16);   // 白い花びら
            e.startColor = new Color(1f, 0.8f, 0.88f, 1f); _burst.Emit(e, 8);
        }
        Vector3 c = transform.position + Vector3.up * 0.7f;
        ElementHitVfx.SpawnElementBurst(ElementKind.Grass, c, 0.8f);
        var snap = GrassBladesFx.Spawn(c - Vector3.up * 0.6f, 0.55f, 14, grow: true);
        snap.SetHeight01(0.7f);
        ElementCatalog.Entry ent = ElementCatalog.Instance != null ? ElementCatalog.Instance.Get(ElementKind.Grass) : null;
        if (ent != null && ent.breakClip != null)
            CombatOneShotAudio.PlayAtPoint(ent.breakClip, c, ent.breakVolume * 0.8f, 0.95f, 1.1f);
        if (_spores != null) _spores.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        // 背中の草も殻と一緒に飛ぶ
        if (_tufts != null) { foreach (var t in _tufts) if (t != null) Destroy(t.gameObject); _tufts = null; }
    }

    void TickMoss()
    {
        if (_moss == null) return;
        if (!Mathf.Approximately(_mossIntensity, _mossTarget))
        {
            float sp = _mossTarget < _mossIntensity ? 5f : 1.5f;
            _mossIntensity = Mathf.MoveTowards(_mossIntensity, _mossTarget, Time.deltaTime * sp);
            _mossMat.SetFloat("_Intensity", _mossIntensity);
            if (_mossIntensity <= 0f && _mossTarget <= 0f)
                _moss.enabled = false;
        }
        // 跳ねて着地するたびに、足もとに小さな芽が出て消える（炎の燃える跡と対）
        if (_hop != null && _mossTarget > 0f)
        {
            bool g = _hop.Grounded;
            if (g && !_wasGrounded && Time.time >= _nextFootprint)
            {
                _nextFootprint = Time.time + 0.35f;
                Vector3 p = transform.position;
                if (Physics.Raycast(p + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    p = hit.point;
                var f = GrassBladesFx.Spawn(p + Vector3.up * 0.01f, 0.32f, 7, grow: true);
                f.SetHeight01(0.28f);
                f.Hold(0.9f, null);
            }
            _wasGrounded = g;
        }
    }

    static Transform FindDeep(Transform t, string n)
    {
        if (t.name == n) return t;
        for (int i = 0; i < t.childCount; i++) { var f = FindDeep(t.GetChild(i), n); if (f != null) return f; }
        return null;
    }

    void LateUpdate()
    {
        TickMoss();
        if (_health != null && _health.IsDead && _mossTarget > 0f && _moss != null)
            _mossTarget = 0f;   // 倒れたら苔もしぼむ
        if (_tufts == null) return;
        if ((_health != null && _health.IsDead) || !isActiveAndEnabled)
        {
            foreach (var t in _tufts) if (t != null) Destroy(t.gameObject);
            _tufts = null;
            return;
        }
        // 骨に付いていく（向きはまっすぐ上のまま。骨の回転・拡大は乗せない）
        for (int i = 0; i < _tufts.Length && i < _bones.Count; i++)
        {
            if (_tufts[i] == null || _bones[i] == null) continue;
            _tufts[i].transform.position = _bones[i].TransformPoint(_local[i]);
            _tufts[i].transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y + i * 70f, 0f);
        }
    }

    void OnDisable()
    {
        if (_tufts != null) foreach (var t in _tufts) if (t != null) t.gameObject.SetActive(false);
    }

    void OnEnable()
    {
        if (_tufts != null) foreach (var t in _tufts) if (t != null) t.gameObject.SetActive(true);
    }

    void OnDestroy()
    {
        if (_tufts != null) foreach (var t in _tufts) if (t != null) Destroy(t.gameObject);
        if (_plates != null) _plates.ShellHit -= OnShellHit;
        if (_mossMat != null) Destroy(_mossMat);
    }
}
